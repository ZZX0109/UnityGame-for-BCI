using System.Collections;
using System.Collections.Generic;
using System;
using FirstPersonSokoban.Interaction;
using FirstPersonSokoban.PlayerSystem;
using FirstPersonSokoban.SaveSystem;
using FirstPersonSokoban.UI;
using FirstPersonSokoban.Presentation;
using Neuralife.XR;
using UnityEngine;

namespace FirstPersonSokoban.Core
{
    public enum GamePhase { Menu, Playing, Animating, Paused, Victory }

    public sealed class PuzzleGameManager : MonoBehaviour
    {
        /// <summary>批处理测试可关闭失焦自动暂停，避免 headless 环境误触发。</summary>
        public static bool AutoPauseOnFocusLoss { get; set; } = true;

        private const float RestartConfirmWindow = 2.5f;
        private const int DeadlockStatesPerFrame = 200;
        private const int DeadlockCacheLimit = 128;
        private const double DeadlockMillisecondsPerFrame = 2.0;

        public static int LevelCount => LevelCatalog.Count;

        private GridManager grid;
        private LevelLoader loader;
        private UndoManager undo;
        private GameUIController ui;
        private PushPreviewView preview;
        private BoxView highlightedBox;

        private GamePhase phaseBeforePause;
        private float restartConfirmUntil;
        private bool deadlockActive;
        private bool hasSession;
        private float pendingDistance;
        private float pendingElapsed;

        // 推动事务：协程句柄 + 推动前快照。中途退出必须取消动画并回滚逻辑状态。
        private Coroutine pushRoutine;
        private BoardSnapshot pendingSnapshot;

        // 运行期死锁搜索：分帧、可取消（generation）、带局面缓存。
        private Coroutine deadlockRoutine;
        private int deadlockGeneration;
        private readonly Dictionary<string, DeadlockReport> deadlockCache =
            new Dictionary<string, DeadlockReport>();

        public BoardState Board { get; private set; }
        public GamePhase Phase { get; private set; } = GamePhase.Menu;
        public int CurrentLevelIndex { get; private set; }
        public float ElapsedSeconds { get; private set; }
        public LevelLoader Loader => loader;
        public string CurrentLevelTitle => LevelCatalog.Get(CurrentLevelIndex).Title;
        public bool DeadlockActive => deadlockActive;
        public bool HasActivePush => pushRoutine != null;
        public bool DeadlockSearchPending => deadlockRoutine != null;
        public int DeadlockCacheCount => deadlockCache.Count;
        public int DeadlockGeneration => deadlockGeneration;
        public string CurrentGuidance => ui == null ? string.Empty : ui.CurrentGuidance;
        public string CurrentDeadlockHint => ui == null ? string.Empty : ui.CurrentDeadlockHint;
        public bool CanContinueSession => hasSession && Board != null && !Board.IsComplete;
        public bool HasProgress => CanContinueSession &&
            (ElapsedSeconds > 0f || Board.PushCount > 0 || loader.Player.DistanceTravelled > 0f);
        public bool AssistanceEnabled { get; private set; } = true;
        public int UndoDepth => undo == null ? 0 : undo.Count;
        /// <summary>Explicit automation can suppress hardware commands while the normal simulation and HUD keep updating.</summary>
        public bool ControlsEnabled { get; set; } = true;

        public void SetAssistanceEnabled(bool enabled)
        {
            AssistanceEnabled = enabled;
            if (!enabled) { preview.Hide(); ui.SetMovementAssist(string.Empty); }
            else if (Phase == GamePhase.Playing) UpdateInteractionPrompt();
        }

        public void Initialize(GridManager gridManager, LevelLoader levelLoader, GameUIController controller)
        {
            grid = gridManager;
            loader = levelLoader;
            loader.Initialize(grid);
            undo = new UndoManager();
            ui = controller;
            ui.Initialize(this);
            preview = PushPreviewView.Create(transform);
            LoadLevel(0);
            ShowMenu();
        }

        private void Update()
        {
            if (PicoXR.Requested && PicoXR.Ready && !PicoXR.HeadTracked) { RequestFocusPause(); return; }
            // timeScale 在暂停时为 0，失焦/暂停期间不会累计有效游戏时间。
            if (Phase == GamePhase.Playing || Phase == GamePhase.Animating)
                ElapsedSeconds += Time.deltaTime;

            if (!ControlsEnabled)
            {
                if (Phase == GamePhase.Playing) UpdateInteractionPrompt();
                return;
            }

            if (PicoXR.Requested ? PicoXR.Controls.Pause.Pressed : Input.GetKeyDown(KeyCode.Escape))
            {
                HandleEscape();
                return;
            }

            if (Phase != GamePhase.Playing) return;
            if (PicoXR.Requested ? PicoXR.Controls.Reset.Pressed : Input.GetKeyDown(KeyCode.R)) { RequestRestart(); return; }
            if (PicoXR.Requested ? PicoXR.Controls.Undo.Pressed && PicoMenuNavigation.ConfirmFrame != Time.frameCount : Input.GetKeyDown(KeyCode.Z)) { Undo(); return; }
            if (PicoXR.Requested ? PicoXR.PrimaryPressed : Input.GetKeyDown(KeyCode.E)) { TryPush(); return; }
            UpdateInteractionPrompt();
        }

        /// <summary>Escape closes settings before changing the underlying game phase.</summary>
        public void HandleEscape()
        {
            if (ui != null && ui.ConfirmationOpen) { ui.CancelConfirmation(); return; }
            if (ui != null && ui.MechanismOpen) { ui.DismissMechanism(); return; }
            if (Phase == GamePhase.Playing && ui != null && ui.DeadlockExplanationOpen)
                { ui.DismissDeadlockExplanation(); return; }
            if (ui != null && ui.SettingsOpen) { ui.CloseSettings(); return; }
            if (Phase == GamePhase.Paused) Resume();
            else if (Phase == GamePhase.Playing || Phase == GamePhase.Animating) Pause();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && AutoPauseOnFocusLoss) RequestFocusPause();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && AutoPauseOnFocusLoss) RequestFocusPause();
        }

        private void OnDestroy()
        {
            CancelActivePush(false);
            CancelDeadlockSearch();
        }

        private void RequestFocusPause()
        {
            if (Phase == GamePhase.Playing || Phase == GamePhase.Animating) Pause();
        }

        public void LoadLevel(int levelIndex)
        {
            // 关卡重建前先彻底结束上一个推动事务；新关卡会整体重置状态，无需回滚。
            CancelActivePush(false);
            CancelDeadlockSearch();
            deadlockCache.Clear();
            hasSession = false;

            Time.timeScale = 1f;
            CurrentLevelIndex = Mathf.Clamp(levelIndex, 0, LevelCount - 1);
            LevelDefinition definition = loader.ReadDefinition(CurrentLevelIndex);
            Board = new BoardState(definition);
            loader.Build(definition);
            loader.SyncViews(Board);
            undo.Clear();
            ElapsedSeconds = 0f;
            Phase = GamePhase.Menu;
            loader.Player.SetInputLocked(true);
            preview.Hide();
            SetHighlight(null);
            deadlockActive = false;
            ui.SetDeadlock(false, string.Empty);
            ui.DismissDeadlockExplanation();
            ui.ClearMessage();
            ui.SetLevel(CurrentLevelIndex + 1, CurrentLevelTitle);
            ui.SetStats(CountCompletedGoals(), Board.Definition.Goals.Count, Board.EffectivePushCount);
        }

        public void StartLevel(int levelIndex)
        {
            LoadLevel(levelIndex);
            Phase = GamePhase.Playing;
            hasSession = true;
            restartConfirmUntil = 0f;
            loader.Player.SetInputLocked(false);
            LockCursor(true);
            ui.ShowHUD();
            UpdateInteractionPrompt();
        }

        // UI entry points protect an existing session; direct StartLevel remains
        // available to reviewed test routes and explicit reset operations.
        public void RequestStartLevel(int levelIndex)
        {
            int target = Mathf.Clamp(levelIndex, 0, LevelCount - 1);
            if (CanContinueSession && target == CurrentLevelIndex) { ContinueSession(); return; }
            ConfirmDiscard("切换关卡将放弃本关进度，是否继续？", () => StartLevel(target));
        }

        public void ContinueSession()
        {
            if (!CanContinueSession) return;
            if (Phase == GamePhase.Paused) { Resume(); return; }
            if (Phase != GamePhase.Menu) return;
            Time.timeScale = 1f;
            Phase = GamePhase.Playing;
            restartConfirmUntil = 0f;
            loader.Player.SetInputLocked(false);
            LockCursor(true);
            ui.ShowHUD();
            RefreshDeadlock();
            UpdateInteractionPrompt();
        }

        public void RequestMenuRestart()
            => ConfirmDiscard("重新开始会清空本关进度，是否继续？", RestartLevel);

        public void RequestExit()
            => ConfirmDiscard("退出后本关局面不会保留，成绩与解锁不受影响。是否退出？", ui.ExitGame);

        private void ConfirmDiscard(string message, Action action)
        {
            if (ui.ConfirmationOpen) return;
            if (!HasProgress) { action(); return; }
            bool restorePlay = Phase == GamePhase.Playing || Phase == GamePhase.Animating;
            if (restorePlay) Pause();
            ui.ShowConfirmation(message, action, restorePlay ? (Action)Resume : null);
        }

        /// <summary>
        /// 返回主菜单不会重建关卡，所以必须先回滚进行中的推动事务，
        /// 否则旧协程会在 timeScale 恢复后继续修改箱子与游戏阶段。
        /// </summary>
        public void ShowMenu()
        {
            CancelActivePush(true);
            CancelDeadlockSearch();
            Time.timeScale = 1f;
            Phase = GamePhase.Menu;
            loader.Player.SetInputLocked(true);
            LockCursor(false);
            preview.Hide();
            SetHighlight(null);
            deadlockActive = false;
            ui.SetDeadlock(false, string.Empty);
            ui.ShowMenu();
            ui.SetMovementAssist(string.Empty);
        }

        public void Pause()
        {
            if (Phase != GamePhase.Playing && Phase != GamePhase.Animating) return;
            phaseBeforePause = Phase;
            Phase = GamePhase.Paused;
            Time.timeScale = 0f; // 动画协程一并冻结，暂停请求不会丢失
            CancelDeadlockSearch();
            loader.Player.SetInputLocked(true);
            LockCursor(false);
            ui.ShowPause();
            ui.SetMovementAssist(string.Empty);
        }

        public void Resume()
        {
            if (Phase != GamePhase.Paused) return;
            Time.timeScale = 1f;
            Phase = phaseBeforePause;

            bool isPlaying = Phase == GamePhase.Playing;
            // SetInputLocked(true) 表示禁止操作：只有 Playing 才解锁，Animating 继续锁定。
            loader.Player.SetInputLocked(!isPlaying);
            // 推动动画虽锁输入，仍需要锁住鼠标让镜头跟随完成。
            LockCursor(Phase == GamePhase.Playing || Phase == GamePhase.Animating);
            ui.ShowHUD();

            if (isPlaying) { RefreshDeadlock(); UpdateInteractionPrompt(); }
            else preview.Hide();
        }

        public void RestartLevel()
        {
            StartLevel(CurrentLevelIndex);
            LabAudio.Play(SoundCue.Reset);
        }

        /// <summary>键盘 R 保留二次确认；菜单按钮通过 RequestMenuRestart 保护进度。</summary>
        public void RequestRestart()
        {
            if (Phase != GamePhase.Playing) return;
            if (Time.unscaledTime <= restartConfirmUntil)
            {
                restartConfirmUntil = 0f;
                RestartLevel();
                return;
            }
            restartConfirmUntil = Time.unscaledTime + RestartConfirmWindow;
            ui.FlashMessage("再按一次 R 确认重置  ·  Z 可撤销上一次推动");
        }

        public void Undo()
        {
            if (Phase != GamePhase.Playing) return;
            if (!undo.CanUndo)
            {
                ui.FlashMessage("还没有可以撤销的推动");
                return;
            }

            BoardSnapshot snapshot = undo.Pop();
            Board.Restore(snapshot);
            ui.DismissDeadlockExplanation();
            loader.SyncViews(Board);
            loader.Player.SetLookRotation(snapshot.PlayerYaw, snapshot.PlayerPitch);
            loader.Player.Teleport(snapshot.PlayerWorld);
            LabAudio.Play(SoundCue.Undo);
            preview.Hide();
            SetHighlight(null);
            UpdateStats();
            RefreshDeadlock();
            UpdateInteractionPrompt();
        }

        public void TryPush()
        {
            if (Phase != GamePhase.Playing || loader.Interactor == null) return;
            AimResult aim = loader.Interactor.EvaluateAim();
            if (!aim.HasBox)
            {
                ui.FlashMessage(string.IsNullOrEmpty(aim.Hint) ? "先对准一个箱子" : aim.Hint);
                return;
            }

            Vector2Int playerGrid = grid.WorldToGrid(loader.Player.transform.position);
            bool aligned = IsAlignedForPush(playerGrid, aim.Box.GridPosition);
            PushAssessment assessment = PushDiagnostics.Evaluate(
                Board, aim.Box.GridPosition, playerGrid, aligned);

            if (!assessment.CanPush)
            {
                aim.Box.FlashDenied();
                LabAudio.Play(SoundCue.Denied);
                ui.FlashMessage(assessment.Message);
                UpdateInteractionPrompt();
                return;
            }

            ui.ClearMessage();
            PushResult push = assessment.Result;
            Phase = GamePhase.Animating;
            loader.Player.SetInputLocked(true);
            preview.Hide();
            SetHighlight(null);
            ui.SetDeadlock(false, string.Empty);
            deadlockActive = false;
            CancelDeadlockSearch();

            // 事务开始：先保存推动前完整局面，撤销记录在动画成功结束后才入栈。
            // 这样中途取消时撤销栈里不会残留一条「没发生的推动」。
            pendingSnapshot = Board.Capture(playerGrid, loader.Player.transform.position,
                loader.Player.LookYaw, loader.Player.LookPitch);
            pendingDistance = loader.Player.DistanceTravelled;
            pendingElapsed = ElapsedSeconds;
            Board.ApplyPush(push);
            aim.Box.SetGridPosition(push.BoxTo);
            ui.SetGuidance(string.Empty);
            ui.SetInteractionPrompt(string.Empty, false);
            ui.SetMovementAssist(string.Empty);
            LabAudio.Play(SoundCue.Push);
            pushRoutine = StartCoroutine(AnimatePush(aim.Box, push));
        }

        /// <summary>
        /// 箱子与玩家都从「当前实际位置」按同一方向平移一格：
        /// 取消了对齐阶段的横向吸附，也取消了动作前后的强制 Teleport。
        /// 玩家跟随比箱子略滞后，并用 SmoothStep 限制起停加速度。
        /// </summary>
        private IEnumerator AnimatePush(BoxView box, PushResult push)
        {
            float duration = GameSettings.PushAnimationDuration;
            Vector3 step = new Vector3(push.Direction.x, 0f, push.Direction.y) * grid.CellSize;
            if (PicoXR.Requested) duration = Mathf.Max(duration, step.magnitude * 1.5f / (0.94f * 1.2f));
            Vector3 playerStart = loader.Player.transform.position;
            Vector3 playerTarget = playerStart + step;
            Vector3 boxStart = box.transform.position;
            Vector3 boxTarget = grid.GridToWorld(push.BoxTo);

            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                float raw = Mathf.Clamp01(elapsed / duration);
                float boxT = Mathf.SmoothStep(0f, 1f, raw);
                float playerT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((raw - 0.06f) / 0.94f));
                box.SnapTo(Vector3.LerpUnclamped(boxStart, boxTarget, boxT));
                Vector3 desired = Vector3.LerpUnclamped(playerStart, playerTarget, playerT);
                loader.Player.MoveControlled(desired - loader.Player.transform.position);
                yield return null;
            }

            box.SnapTo(boxTarget);
            Vector3 residual = playerTarget - loader.Player.transform.position;
            residual.y = 0f;
            if (residual.magnitude > 0.001f && residual.magnitude < 0.5f)
                loader.Player.MoveControlled(residual);

            // 事务提交：动画完整跑完，这一步才成为可撤销的历史。
            if (pendingSnapshot != null)
            {
                undo.Record(pendingSnapshot);
                pendingSnapshot = null;
            }
            pushRoutine = null;

            loader.SyncViews(Board, true);
            UpdateStats();
            if (Board.IsComplete) LabAudio.Play(SoundCue.Victory);
            else if (Board.IsGoal(push.BoxTo) && !Board.IsGoal(push.BoxFrom)) LabAudio.Play(SoundCue.Goal);

            if (Board.IsComplete)
            {
                Phase = GamePhase.Victory;
                hasSession = false;
                loader.Player.SetInputLocked(true);
                LockCursor(false);
                SaveManager.RecordCompletion(CurrentLevelIndex, Board.EffectivePushCount, ElapsedSeconds, LevelCount);
                ui.ShowVictory(CurrentLevelIndex, LevelCount, ElapsedSeconds, Board.PushCount,
                    Board.EffectivePushCount, Board.UndoCount, loader.Player.DistanceTravelled,
                    CountCompletedGoals(), Board.Definition.Goals.Count);
            }
            else
            {
                Phase = GamePhase.Playing;
                loader.Player.SetInputLocked(false);
                RefreshDeadlock();
                UpdateInteractionPrompt();
            }
        }

        /// <summary>
        /// 结束推动事务。rollback=true 用于「不重建关卡」的退出（返回主菜单）：
        /// 停止协程并把箱子、玩家位置、视角、统计一起恢复到推动前。
        /// rollback=false 用于关卡即将整体重建，只需停止协程。
        /// </summary>
        private void CancelActivePush(bool rollback)
        {
            if (pushRoutine != null)
            {
                StopCoroutine(pushRoutine);
                pushRoutine = null;
            }

            BoardSnapshot snapshot = pendingSnapshot;
            pendingSnapshot = null;
            if (!rollback || snapshot == null || Board == null || loader == null) return;

            Board.Rollback(snapshot);
            ElapsedSeconds = pendingElapsed;
            loader.SyncViews(Board);
            if (loader.Player != null)
            {
                loader.Player.Teleport(snapshot.PlayerWorld);
                loader.Player.SetLookRotation(snapshot.PlayerYaw, snapshot.PlayerPitch);
                loader.Player.RestoreDistance(pendingDistance);
            }
            if (preview != null) preview.Hide();
            SetHighlight(null);
            if (ui != null) UpdateStats();
        }

        private bool IsAlignedForPush(Vector2Int playerGrid, Vector2Int boxGrid)
        {
            Vector2Int direction = boxGrid - playerGrid;
            if (direction.sqrMagnitude != 1 || loader.Player == null) return false;

            Vector3 current = loader.Player.transform.position;
            Vector3 center = grid.GridToWorld(playerGrid, current.y);
            Vector3 offset = current - center;
            float lateral = direction.x != 0 ? Mathf.Abs(offset.z) : Mathf.Abs(offset.x);
            float axial = direction.x != 0 ? Mathf.Abs(offset.x) : Mathf.Abs(offset.z);
            return lateral <= 0.5f && axial < grid.CellSize * 0.49f;
        }

        private void UpdateInteractionPrompt()
        {
            // Keep visual selection feedback; text is shown only after a failed push.
            AimResult aim = loader.Interactor.EvaluateAim();
            SetHighlight(aim.HasBox ? aim.Box : null);
            if (!aim.HasBox) { preview.Hide(); return; }

            Vector2Int playerGrid = grid.WorldToGrid(loader.Player.transform.position);
            PushAssessment assessment = PushDiagnostics.Evaluate(
                Board, aim.Box.GridPosition, playerGrid, IsAlignedForPush(playerGrid, aim.Box.GridPosition));
            if (AssistanceEnabled && assessment.CanPush)
                preview.Show(grid.GridToWorld(assessment.Result.BoxTo));
            else preview.Hide();
        }

        /// <summary>
        /// 静态死锁立即判定；需要完整搜索时改为分帧协程，每帧最多展开 200 个状态。
        /// generation 让撤销 / 再推动 / 切关卡自动作废旧搜索，结果不会过期写回。
        /// </summary>
        private void RefreshDeadlock()
        {
            CancelDeadlockSearch();
            int generation = deadlockGeneration;
            deadlockActive = false;
            ui.SetDeadlock(false, string.Empty);
            if (Board.IsComplete) return;

            if (DeadlockDetector.TryEvaluateStatic(Board, out DeadlockReport staticReport))
            {
                if (staticReport.Status == DeadlockStatus.Playable) return;
                ApplyDeadlockReport(staticReport);
                return;
            }

            Vector2Int playerGrid = grid.WorldToGrid(loader.Player.transform.position);
            string signature = DeadlockDetector.Signature(Board, playerGrid);
            if (deadlockCache.TryGetValue(signature, out DeadlockReport cached))
            {
                ApplyDeadlockReport(cached);
                return;
            }

            SolverSession session = DeadlockDetector.CreateSession(
                Board, playerGrid, DeadlockDetector.DefaultBudget);
            deadlockRoutine = StartCoroutine(RunDeadlockSearch(session, signature, generation));
        }

        private IEnumerator RunDeadlockSearch(SolverSession session, string signature, int generation)
        {
            while (!session.IsDone)
            {
                if (Time.timeScale <= 0f) { yield return null; continue; }
                session.Step(DeadlockStatesPerFrame, DeadlockMillisecondsPerFrame);
                yield return null;
            }

            deadlockRoutine = null;
            if (generation != deadlockGeneration || Board == null || Board.IsComplete) yield break;

            DeadlockReport report = DeadlockDetector.Classify(session.Result);
            if (deadlockCache.Count >= DeadlockCacheLimit) deadlockCache.Clear();
            deadlockCache[signature] = report;
            ApplyDeadlockReport(report);
        }

        private void ApplyDeadlockReport(DeadlockReport report)
        {
            // Keep diagnostics and solver behavior without unsolicited hint overlays.
            deadlockActive = report.Status == DeadlockStatus.Deadlocked;
        }

        private void CancelDeadlockSearch()
        {
            deadlockGeneration++;
            if (deadlockRoutine != null)
            {
                StopCoroutine(deadlockRoutine);
                deadlockRoutine = null;
            }
        }

        private void SetHighlight(BoxView box)
        {
            if (highlightedBox == box) return;
            if (highlightedBox != null) highlightedBox.SetHighlighted(false);
            highlightedBox = box;
            if (highlightedBox != null) highlightedBox.SetHighlighted(true);
        }

        private int CountCompletedGoals()
        {
            int completed = 0;
            foreach (Vector2Int goal in Board.Definition.Goals)
                if (Board.HasBoxAt(goal)) completed++;
            return completed;
        }

        private void UpdateStats()
        {
            ui.SetStats(CountCompletedGoals(), Board.Definition.Goals.Count, Board.EffectivePushCount);
        }

        private static void LockCursor(bool locked)
        {
            if (PicoXR.Requested) locked = false;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
