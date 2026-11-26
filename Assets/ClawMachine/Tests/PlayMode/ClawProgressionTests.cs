using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace ClawMachine.Tests.PlayMode
{
    // State setup here isolates manager/Canvas routing. Physical recovery is
    // exercised separately by ClawOptimizationTests and ClawSmokeTests.
    public sealed class ClawProgressionTests
    {
        private ClawGameManager game;
        private bool oldFocus;
        private sealed class PulseInput : IClawInputSource
        {
            public bool Grab;
            public ClawInputFrame Read() { bool value = Grab; Grab = false; return new ClawInputFrame { Grab = value }; }
        }
        private PulseInput input;
        [SetUp] public void Setup()
        { oldFocus = ClawGameManager.AutoPauseOnFocusLoss; ClawGameManager.AutoPauseOnFocusLoss = false; Time.timeScale = 1; }
        [TearDown] public void Cleanup()
        { if (game) game.ReturnToMenu(); Time.timeScale = 1; ClawGameManager.AutoPauseOnFocusLoss = oldFocus; }

        [UnityTest]
        public IEnumerator ExhaustedChallenge_ButtonAndInputRestartWithFullAttempts()
        {
            yield return Load(); game.StartGame(); Time.timeScale = 0;
            Finish(false);
            yield return null; yield return null;
            var ui = game.GetComponent<ClawGameUI>();
            StringAssert.Contains("机会已用完", ui.FeedbackText);
            Button restart = FindButton("重新闯关");
            int epoch = game.Task.Session.SessionId;
            game.ContinueChallenge(); game.ContinueChallenge();
            Assert.AreEqual(epoch + 1, game.Task.Session.SessionId);
            AssertFresh(0);
            Finish(false); yield return null; yield return null;
            FindButton("重新闯关").onClick.Invoke(); AssertFresh(0);
            Finish(false); input.Grab = true; yield return null;
            AssertFresh(0);
        }

        [UnityTest]
        public IEnumerator AwardedChallenge_OffersNextImmediatelyAndFinalLevelCompletes()
        {
            yield return Load(); game.StartGame(); Time.timeScale = 0;
            var ui = game.GetComponent<ClawGameUI>();
            for (int index = 0; index < game.Challenges.Count; index++)
            {
                // The last available attempt may still win and must offer Next.
                Finish(true); yield return null; yield return null;
                Assert.IsTrue(game.ChallengeFinished); Assert.AreEqual(0, game.Task.Session.Remaining);
                if (index == game.Challenges.Count - 1)
                {
                    Assert.IsFalse(game.HasNextChallenge);
                    FindButton("完成闯关").onClick.Invoke();
                    Assert.IsTrue(game.InMenu); Assert.AreEqual(index, game.SelectedChallengeIndex);
                    yield break;
                }
                Button next = FindButton("下一关");
                Assert.IsFalse(ui.CompactPlay);
                Assert.IsFalse(ui.OwnedCanvas.transform.Find("Safe area/Grab status").gameObject.activeInHierarchy);
                int epoch = game.Task.Session.SessionId;
                if (index == 1) { input.Grab = true; yield return null; }
                else { next = FindButton("下一关"); next.onClick.Invoke(); next.onClick.Invoke(); }
                Assert.AreEqual(epoch + 1, game.Task.Session.SessionId, "Repeated completion must not skip a level.");
                AssertFresh(index + 1);
            }
        }

        [UnityTest]
        public IEnumerator NextChallenge_IsBlockedDuringPlayPauseSettingsAndResetConfirmation()
        {
            yield return Load(); game.StartGame(); Time.timeScale = 0;
            int epoch = game.Task.Session.SessionId;
            game.ContinueChallenge(); Assert.AreEqual(epoch, game.Task.Session.SessionId);
            Finish(true);
            game.Pause(true); game.ContinueChallenge(); Assert.AreEqual(0, game.SelectedChallengeIndex);
            game.Pause(false); game.OpenSettings(); game.ContinueChallenge(); Assert.AreEqual(0, game.SelectedChallengeIndex);
            game.CloseSettings(); game.RequestReset(); game.ContinueChallenge(); Assert.AreEqual(0, game.SelectedChallengeIndex);
            game.DeclineReset(); game.ContinueChallenge(); AssertFresh(1);
        }

        [UnityTest]
        public IEnumerator LastChanceRabbit_RequiresRestartAndRestoresBothTargets()
        {
            yield return Load(); Assert.IsTrue(game.SelectChallenge(1)); game.StartGame();
            Time.timeScale = 0;
            var session = game.Task.Session;
            session.Reset(1, true); Assert.IsTrue(session.BeginAttempt());
            foreach (var state in new[] { GraspState.ContactDescent, GraspState.Closing, GraspState.Lifting, GraspState.Transporting, GraspState.Releasing })
                Assert.IsTrue(session.Advance(state));
            session.MarkReleased(); Assert.IsTrue(session.Advance(GraspState.Settling));
            Assert.IsFalse(session.TryAward(session.SessionId, session.AttemptId, "amber-fox", game.Task.TargetId, true, true));
            Assert.IsTrue(session.TryAward(session.SessionId, session.AttemptId, "cloud-bunny", game.Task.TargetId, true, true));
            Assert.IsFalse(session.TryAward(session.SessionId, session.AttemptId, "amber-fox", game.Task.TargetId, true));
            Assert.IsTrue(session.Advance(GraspState.Returning)); Assert.IsTrue(session.Advance(GraspState.Result));
            Assert.IsTrue(game.ChallengeFinished); Assert.IsFalse(session.Awarded);
            yield return null; yield return null;
            FindButton("重新闯关").onClick.Invoke();
            AssertFresh(1); Assert.AreEqual("cloud-bunny", game.Task.Prize.PrizeId);
            Assert.IsFalse(session.CollectedFirstTarget); Assert.AreEqual(5, session.Remaining);
        }

        private void Finish(bool award)
        {
            ClawSession session = game.Task.Session;
            session.Reset(1, true); Assert.IsTrue(session.BeginAttempt());
            foreach (GraspState state in new[] { GraspState.ContactDescent, GraspState.Closing, GraspState.Lifting,
                GraspState.Transporting, GraspState.Releasing }) Assert.IsTrue(session.Advance(state));
            session.MarkReleased(); Assert.IsTrue(session.Advance(GraspState.Settling));
            if (award) Assert.IsTrue(session.TryAward(session.SessionId, session.AttemptId, game.Task.Challenge.targetId, game.Task.Challenge.targetId, true));
            Assert.IsTrue(session.Advance(GraspState.Result));
        }
        private void AssertFresh(int index)
        {
            Assert.IsFalse(game.InMenu); Assert.AreEqual(index, game.SelectedChallengeIndex);
            Assert.AreSame(game.Challenges[index], game.Task.Challenge);
            Assert.AreEqual(GraspState.Aiming, game.Task.Session.State);
            Assert.AreEqual(0, game.Task.Session.AttemptId);
            Assert.AreEqual(game.Task.Challenge.attemptLimit, game.Task.Session.Remaining);
            Assert.IsFalse(game.Task.Session.Awarded);
        }
        private Button FindButton(string caption)
        {
            foreach (Button button in game.GetComponent<ClawGameUI>().GetComponentsInChildren<Button>())
                if (button.gameObject.activeInHierarchy && button.name.StartsWith(caption)) return button;
            Assert.Fail("Missing visible action: " + caption); return null;
        }
        private IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/ClawMachine/Scenes/ClawMachineScene.unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync("ClawMachineScene", LoadSceneMode.Single);
#endif
            yield return null;
            game = Object.FindObjectOfType<ClawGameManager>(); Assert.NotNull(game);
            input = new PulseInput(); game.SetInputSource(input);
        }
    }
}
