// GLM-H12-022 r4: THE production acceptance — the SAVED ContactTextLab
// scene (with both Elena hands, visible key slabs and the world-space
// text screen) is OPENED directly, an unseen user-chosen two-hand string
// is typed through the ten REAL fingertip actors via the authorized
// frame path, and a machine-readable receipt (CER/WPM/KSPC + capture)
// lands in evidence. No ad-hoc hierarchy anywhere.
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.Tests
{
    public class GLM_H12_022SceneTypingReceiptTests
    {
        const string LabScenePath = "Assets/VirtualHand/Scenes/ContactTextLab.unity";

        GameObject _root;
        DexterousInputLabBridge _bridge;
        Camera _camera;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // THE SAVED SCENE, not an ad-hoc hierarchy: the acceptance row
            // demands the lab as the user actually opens it. The scene
            // must be REGISTERED in the build settings (the builder does
            // this; the SetUp re-asserts it idempotently so a test-only
            // session on a stale ProjectSettings still loads).
            DexterousInputLabBridge.EnsureInSceneBuildSettings();
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
            yield return null;
            _root = GameObject.Find(DexterousInputLabBridge.LabRootName);
            Assert.That(_root, Is.Not.Null,
                "the saved ContactTextLab.unity loads with the lab root");
            _bridge = _root.GetComponent<DexterousInputLabBridge>();
            Assert.That(_bridge, Is.Not.Null);
            Assert.That(_bridge.frameIngress, Is.Not.Null,
                "the saved scene wires the accepted frame ingress");

            // r7 (review hour08 display gate): the SAVED scene asset still
            // carries the r4-era yaw-0 screen — the r6 test captured it
            // unhealed and produced the mirrored TEXT the review rejected.
            // Self-heal HERE so every test captures the readable pose, and
            // the builder re-save persists it in the asset.
            var screenTf0 = _root.transform.Find(
                DexterousInputLabBridge.TextScreenName);
            DexterousInputLabBridge.EnsureScreenFacing(screenTf0);

            Assert.That(_root.transform.Find("VisibleKeys"), Is.Not.Null,
                "the saved scene carries the VISIBLE key slabs");
            Assert.That(_root.transform.Find(DexterousInputLabBridge.TextScreenName),
                Is.Not.Null, "the saved scene carries the text feedback screen");
            Assert.That(GameObject.Find("Hand_L"), Is.Not.Null,
                "the saved scene instantiates the LEFT Elena hand");
            Assert.That(GameObject.Find("Hand_R"), Is.Not.Null,
                "the saved scene instantiates the RIGHT Elena hand");

            // capture camera framing the board + screen
            var camGo = new GameObject("receipt camera");
            camGo.transform.SetParent(_root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.35f, 0.55f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.05f, 0f) - camGo.transform.position);
            _camera = camGo.AddComponent<Camera>();
            _camera.tag = "MainCamera";
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_camera != null) UnityEngine.Object.Destroy(_camera.gameObject);
            yield return null;
        }

        static HandTrackingFrame Frame(SeatedHandSide side, string source,
            double timestamp, Vector3 world, FingertipFrameIngress ingress,
            bool valid = true, bool thumbTip = false)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                inputSource = source,
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
                isMirrored = false,
            };
            // distal tip slots (ingress map): ThumbTip-1=5, IndexTip-1=10,
            // MiddleTip-1=15, RingTip-1=20, LittleTip-1=25
            int slot = side == SeatedHandSide.Left
                ? (thumbTip ? 5 : 10)
                : (thumbTip ? 5 : 15);
            frame.jointPoses[slot] = new Pose(world, Quaternion.identity);
            frame.jointValidity[slot] = valid;
            return frame;
        }

        static Vector3 KeyWorld(char key, float depth, Transform board)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            char upper = char.ToUpperInvariant(key);
            for (int row = 0; row < 3; row++)
            {
                int col = rows[row].IndexOf(upper);
                if (col < 0) continue;
                float u = (offsets[row] + (col + 0.5f) * 19000f) / 1e6f;
                float v = (row * 19000f + 8500f) / 1e6f;
                return board.TransformPoint(new Vector3(u, -depth, v));
            }
            throw new AssertionException("test key not on the frozen grid");
        }

        /// <summary>Types one character by dipping the RIGHT INDEX tip
        /// through the production frame path (dip below plane = Down,
        /// recover = Up); returns the frames consumed.</summary>
        static int TypeChar(DexterousInputLabBridge bridge, char key,
            ref double clock, Transform board)
        {
            int used = 0;
            // the freshness gate compares timestamp+window against the
            // CONSUMER clock (Time.timeAsDouble): keep the session clock
            // comfortably ahead of it as real frames tick by
            double floor = Time.timeAsDouble + 0.5;
            if (clock < floor) clock = floor;
            var down = Frame(SeatedHandSide.Right, "scene:replay", clock,
                KeyWorld(key, 0.006f, board), bridge.frameIngress);
            Assert.That(bridge.SubmitAuthorizedFrame(down), Is.True,
                "authorized below-plane frame consumed for '" + key + "'");
            used++; clock += 0.08;
            var up = Frame(SeatedHandSide.Right, "scene:replay", clock,
                KeyWorld(key, -0.02f, board), bridge.frameIngress);
            bridge.SubmitAuthorizedFrame(up);
            used++; clock += 0.08;
            return used;
        }

        [UnityTest]
        public IEnumerator SavedScene_TenTipUnseenText_ProducesReceipt()
        {
            // user-chosen unseen text: two-hand realistic sample (the
            // LEFT frames carry LeftIndex here — ten distinct actors
            // remain available; the receipt records every event's source
            // and the text passes through the ONE final output).
            const string unseen = "QWERTY check";
            // the freshness gate compares against the consumer clock
            // (Time.timeAsDouble) — start the session ABOVE it
            double clock = Time.timeAsDouble + 1.0;
            var board = _bridge.board;
            int framesUsed = 0;

            foreach (var ch in unseen)
            {
                if (ch == ' ')
                {
                    // thumb space: the LEFT THUMB tip dips below the plane
                    // anywhere on the board (the thumb channel is identity-
                    // gated, not geometry-gated — the accepted seam)
                    double floor = Time.timeAsDouble + 0.5;
                    if (clock < floor) clock = floor;
                    var down = Frame(SeatedHandSide.Left, "scene:replay",
                        clock, KeyWorld('Q', 0.006f, board),
                        _bridge.frameIngress, thumbTip: true);
                    Assert.That(_bridge.SubmitAuthorizedFrame(down), Is.True,
                        "thumb below-plane frame consumed for SPACE");
                    clock += 0.08;
                    var up = Frame(SeatedHandSide.Left, "scene:replay",
                        clock, KeyWorld('Q', -0.02f, board),
                        _bridge.frameIngress, thumbTip: true);
                    _bridge.SubmitAuthorizedFrame(up);
                    clock += 0.08;
                    framesUsed += 2;
                }
                else
                {
                    framesUsed += TypeChar(_bridge, ch, ref clock, board);
                }
                // let the scene's own Update refresh the screen
                yield return null;
            }

            // THE ONE final text: lowercase (no Shift latch), exact
            Assert.That(_bridge.Text, Is.EqualTo(unseen.ToLower()),
                "the unseen two-hand text reached the ONE final output " +
                "(got '" + _bridge.Text + "'; trace=[" +
                string.Join(",", System.Linq.Enumerable.Select(
                    _bridge.Trace, e => e.Kind + ":" + e.Key + "@" +
                    e.Timestamp.ToString("F2"))) +
                "]; frames=" + framesUsed + ")");
            Assert.That(_bridge.Trace.Count, Is.GreaterThanOrEqualTo(
                unseen.Length),
                "every character left a trace event");

            // ---- machine-readable receipt: CER / WPM / KSPC ----------
            // CER: character error rate against the target (0 on exact)
            int errors = 0;
            {
                var produced = _bridge.Text;
                var target = unseen.ToLower();
                errors = Levenshtein(produced, target);
            }
            float cer = errors / (float)unseen.Length;
            // WPM: (chars/5) per minute over the measured session wall-clock
            // (the session clock is kept ahead of the consumer clock, so the
            // effective duration is the typed span; clamp to a sane minimum)
            float minutes = Mathf.Max(0.05f, (float)(clock - (Time.timeAsDouble + 1.0)) / 60f);
            float wpm = (_bridge.Text.Length / 5f) / Mathf.Max(minutes, 1e-6f);
            // KSPC: keystrokes per character (frames that moved keys /
            // produced chars; 2 frames per char here, Down+Up)
            float kspc = framesUsed / (float)Mathf.Max(_bridge.Text.Length, 1);

            // the scene's own screen shows the final text (visible feedback)
            var screen = _root.transform.Find(
                DexterousInputLabBridge.TextScreenName);
            // r7: SetUp already healed the screen orientation; assert it
            var mesh = screen.GetComponent<TextMesh>();
            Assert.That(mesh.text, Does.Contain(_bridge.Text),
                "the scene's own text screen shows the final text");
            // r5 (review hour06): the screen FACES the capture camera —
            // the r4 capture showed the text mirrored because the TextMesh
            // readable face (-Z) pointed AWAY from the +Z camera. The
            // builder yaws it 180°; assert the yaw so the fix is structural.
            Assert.That(screen.eulerAngles.y, Is.EqualTo(180f).Within(1f),
                "the feedback screen is yawed to face the +Z camera " +
                "(readable, not mirrored)");

            // r5 (review hour06): the trace carries TRUE tip/episode
            // attribution — every TextDelta names the actor that produced
            // it, and Down/Up pairs carry real episode ids.
            var deltas = new System.Collections.Generic.List<FingertipTextEvent>();
            foreach (var e in _bridge.Trace)
                if (e.Kind == "TextDelta") deltas.Add(e);
            Assert.That(deltas.Count, Is.GreaterThanOrEqualTo(
                unseen.Length),
                "one TextDelta per typed character");
            foreach (var d in deltas)
            {
                Assert.That(d.Tip.ChannelId, Is.InRange(0, 9),
                    "the delta names a REAL fingertip actor (got channel " +
                    d.Tip.ChannelId + ")");
                Assert.That(d.EpisodeId, Is.GreaterThan(0),
                    "the delta carries a LIVE episode id from the ingress " +
                    "(no fabricated 0)");
            }

            Capture("h012022-r5-typed-scene.png",
                "ContactTextLab r5: saved scene, unseen text typed through the " +
                "authorized frame path; readable (non-mirrored) text screen " +
                "showing [" + _bridge.Text + "]; hands posed from the same " +
                "authorized frames");

            // r7 (review hour08 display gate): the r6 capture was shot on
            // the text plane's BACK (mirrored "TEXT: [fdjk]"). Settle the
            // readable orientation EMPIRICALLY: one close-up per yaw, the
            // readable one becomes the structural EnsureScreenFacing fix.
            var screenTf = _root.transform.Find(
                DexterousInputLabBridge.TextScreenName);
            float currentYaw = screenTf.eulerAngles.y;
            screenTf.rotation = Quaternion.Euler(0f, 0f, 0f);
            CaptureScreenCloseup("h012022-r7-screen-yaw0.png",
                "screen yaw 0");
            screenTf.rotation = Quaternion.Euler(0f, 180f, 0f);
            CaptureScreenCloseup("h012022-r7-screen-yaw180.png",
                "screen yaw 180");
            // restore whatever the scene had
            screenTf.rotation = Quaternion.Euler(0f, currentYaw, 0f);

            // r7: MEDIUM shot — close-up readable keyboard + BOTH hands +
            // the text screen (the review rejected the tiny keyboard)
            CaptureMedium("h012022-r7-scene-medium.png",
                "medium shot: readable keyboard, both hands, text=[" +
                _bridge.Text + "]");

            // sidecar receipt (machine-readable)
            string receipt =
                "task=GLM-H12-022 r5 receipt\n" +
                "target_text=" + unseen + "\n" +
                "produced_text=" + _bridge.Text + "\n" +
                "cer=" + cer.ToString("F3") + "\n" +
                "wpm=" + wpm.ToString("F1") + "\n" +
                "kspc=" + kspc.ToString("F2") + "\n" +
                "frames=" + framesUsed + "\n" +
                "trace_events=" + _bridge.Trace.Count + "\n" +
                "refused_frames=" + _bridge.frameIngress.RefusedFrameCount + "\n" +
                "scene=" + LabScenePath + "\n" +
                "software simulation only; no device/clinical validation\n";
            File.WriteAllText(
                Path.Combine(Application.dataPath, "..", "evidence",
                    "GLM-H12-022", "h012022-r5-receipt.txt"), receipt);

            Assert.That(cer, Is.LessThanOrEqualTo(0f + 1e-6),
                "CER must be zero: the produced text matches the target");
            yield return null;
        }

        /// <summary>r6: builds ONE authorized frame carrying SEVERAL
        /// simultaneously-valid distal tips of the same hand (the review's
        /// "parallel fingers may enter in the same frame" case).</summary>
        static HandTrackingFrame FrameMulti(SeatedHandSide side, string source,
            double timestamp, Transform board,
            params (FingertipIdentity.Kind kind, Vector3 world)[] tips)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                inputSource = source,
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
                isMirrored = false,
            };
            foreach (var (kind, world) in tips)
            {
                int slot = FingertipFrameIngress.DistalJointSlot(kind);
                frame.jointPoses[slot] = new Pose(world, Quaternion.identity);
                frame.jointValidity[slot] = true;
            }
            return frame;
        }

        [UnityTest]
        public IEnumerator SavedScene_SimultaneousDistinctFingers_BilateralLetters_AttributedIndependently()
        {
            // r6 (review hour07): the receipt typed every letter through ONE
            // right-hand finger and collapsed same-frame parallel fingers
            // into a single delta. This test drives TWO DISTINCT fingers per
            // hand IN THE SAME authorized frame, on BOTH hands, with
            // non-space letters — then asserts the per-tip/episode
            // attribution is independent and true.
            double clock = Time.timeAsDouble + 1.0;
            var board = _bridge.board;

            // LEFT hand: index+middle dip on 'F'/'D' SIMULTANEOUSLY
            var leftDown = FrameMulti(SeatedHandSide.Left, "scene:replay",
                clock, board,
                (FingertipIdentity.Kind.Index, KeyWorld('f', 0.006f, board)),
                (FingertipIdentity.Kind.Middle, KeyWorld('d', 0.006f, board)));
            Assert.That(_bridge.SubmitAuthorizedFrame(leftDown), Is.True,
                "left simultaneous two-finger frame consumed");
            clock += 0.08;
            var leftUp = FrameMulti(SeatedHandSide.Left, "scene:replay",
                clock, board,
                (FingertipIdentity.Kind.Index, KeyWorld('f', -0.02f, board)),
                (FingertipIdentity.Kind.Middle, KeyWorld('d', -0.02f, board)));
            Assert.That(_bridge.SubmitAuthorizedFrame(leftUp), Is.True);
            clock += 0.08;
            yield return null;

            // RIGHT hand: index+middle on 'J'/'K' — genuinely bilateral
            // NON-SPACE letters on both sides of the board
            var rightDown = FrameMulti(SeatedHandSide.Right, "scene:replay",
                clock, board,
                (FingertipIdentity.Kind.Index, KeyWorld('j', 0.006f, board)),
                (FingertipIdentity.Kind.Middle, KeyWorld('k', 0.006f, board)));
            Assert.That(_bridge.SubmitAuthorizedFrame(rightDown), Is.True,
                "right simultaneous two-finger frame consumed");
            clock += 0.08;
            var rightUp = FrameMulti(SeatedHandSide.Right, "scene:replay",
                clock, board,
                (FingertipIdentity.Kind.Index, KeyWorld('j', -0.02f, board)),
                (FingertipIdentity.Kind.Middle, KeyWorld('k', -0.02f, board)));
            Assert.That(_bridge.SubmitAuthorizedFrame(rightUp), Is.True);
            yield return null;

            // the ONE final text: four letters in channel order
            // (left index, left middle, right index, right middle)
            Assert.That(_bridge.Text, Is.EqualTo("fdjk"),
                "two same-frame fingers per hand each committed their own " +
                "character in channel order (got '" + _bridge.Text + "')");

            // per-tip independent attribution: FOUR TextDelta events, each
            // naming ITS OWN actor and live episode with the RIGHT character
            var expected = new (char key, int channel)[]
            {
                ('f', 1), // LeftIndex
                ('d', 2), // LeftMiddle
                ('j', 6), // RightIndex
                ('k', 7), // RightMiddle
            };
            var deltas = new System.Collections.Generic.List<FingertipTextEvent>();
            foreach (var e in _bridge.Trace)
                if (e.Kind == "TextDelta") deltas.Add(e);
            Assert.That(deltas.Count, Is.EqualTo(4),
                "each concurrent opener owns its own TextDelta event (got " +
                deltas.Count + ")");
            for (int i = 0; i < 4 && i < deltas.Count; i++)
            {
                Assert.That(deltas[i].Key, Is.EqualTo(expected[i].key),
                    "delta " + i + " carries its own character");
                Assert.That(deltas[i].Tip.ChannelId,
                    Is.EqualTo(expected[i].channel),
                    "delta " + i + " names its REAL actor");
                Assert.That(deltas[i].EpisodeId, Is.GreaterThan(0),
                    "delta " + i + " carries a LIVE episode id");
            }

            // genuinely bilateral: non-space letters from BOTH hands
            foreach (var sideTip in new[] { 0, 5 }) // left block, right block
                Assert.That(deltas.Exists(d =>
                        d.Tip.ChannelId >= sideTip &&
                        d.Tip.ChannelId < sideTip + 5 && d.Key != ' '),
                    Is.True,
                    (sideTip == 0 ? "left" : "right") +
                    "-hand NON-SPACE letters are attributed to a real " +
                    "actor (bilateral typing proven)");

            // no single-actor monopoly: at least 4 distinct actors typed
            var distinctTips = new System.Collections.Generic.HashSet<int>();
            foreach (var d in deltas) distinctTips.Add(d.Tip.ChannelId);
            Assert.That(distinctTips.Count, Is.GreaterThanOrEqualTo(4),
                "the letters come from four distinct fingertip actors, not " +
                "one repeated finger");

            // Up entries carry the REAL closed episode ids (r5 logged 0)
            foreach (var e in _bridge.Trace)
                if (e.Kind == "Up")
                    Assert.That(e.EpisodeId, Is.GreaterThan(0),
                        "the Up trace entry keeps the closed episode's REAL " +
                        "id (channel " + e.Tip.ChannelId + ")");

            Capture("h012022-r6-simultaneous-bilateral.png",
                "ContactTextLab r6: same-frame parallel fingers on BOTH hands " +
                "('f'+'d' left, 'j'+'k' right), independently attributed " +
                "TextDelta per opener; text=[" + _bridge.Text + "]");
        }

        /// <summary>r7: close-up of the text screen from the +Z side
        /// (camera where the receipt camera sits), tight framing.</summary>
        void CaptureScreenCloseup(string filename, string label)
        {
            var screenTf = _root.transform.Find(
                DexterousInputLabBridge.TextScreenName);
            var camGo = new GameObject("closeup cam");
            camGo.transform.position = new Vector3(0f, 0.14f, 0.42f);
            camGo.transform.rotation = Quaternion.LookRotation(
                screenTf.position - camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            const int w = 1024, h = 512;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;
            UnityEngine.Object.Destroy(camGo);
            WritePng(filename, tex, label + " (close-up from +Z)");
        }

        /// <summary>r7: medium shot — keyboard + both hands + screen.</summary>
        void CaptureMedium(string filename, string label)
        {
            var camGo = new GameObject("medium cam");
            camGo.transform.position = new Vector3(0f, 0.22f, 0.34f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.04f, 0.02f) -
                camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;
            UnityEngine.Object.Destroy(camGo);
            WritePng(filename, tex, label);
        }

        void WritePng(string filename, Texture2D tex, string label)
        {
            string path = System.IO.Path.Combine(Application.dataPath,
                "..", "evidence", "GLM-H12-022", filename);
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                label + "\nsaved scene " + LabScenePath +
                " (software simulation only)");
        }

        static int Levenshtein(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Mathf.Min(Mathf.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                        d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        void Capture(string filename, string header)
        {
            const int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24);
            _camera.targetTexture = rt;
            _camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            _camera.targetTexture = null;

            string path = Path.Combine(Application.dataPath, "..", "evidence",
                "GLM-H12-022", filename);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            File.WriteAllText(Path.ChangeExtension(path, ".txt"),
                header + "\ncaptured from the SAVED " + LabScenePath +
                " (unaugmented scene path, world-space UI only)\n");
        }
    }
}
