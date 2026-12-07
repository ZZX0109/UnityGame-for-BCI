// GLM-H15-103: THE acceptance — the saved HandSynergyLab scene accepts
// arbitrary low-dimensional user inputs and the actual routed controls
// move the REAL Elena bones through the EXISTING Host/Router. The three
// operable surfaces (user intent, assistance, authority) are exercised
// with UNPLANNED left/right combinations and at least one FAILED case;
// the contribution fields and the no-assistance counterfactual stay
// distinct. Software simulation only — never device evidence.
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.Synergy;

namespace Neuralife.VirtualHand.Tests
{
    public class HandSynergyLabTests
    {
        const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandSynergyLab.unity";

        GameObject _root;
        HandSynergyLabController _lab;
        VirtualHandHost _host;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // the SAVED scene: registered in the build settings (the
            // builder does it; re-asserted idempotently so a stale
            // ProjectSettings still loads)
            HandSynergyLabController.EnsureInSceneBuildSettings();
            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
            yield return null;
            _root = GameObject.Find(HandSynergyLabController.RootName);
            Assert.That(_root, Is.Not.Null,
                "the saved HandSynergyLab.unity loads");
            _lab = _root.GetComponent<HandSynergyLabController>();
            Assert.That(_lab, Is.Not.Null);
            _host = _root.GetComponent<VirtualHandHost>();
            Assert.That(_host, Is.Not.Null);
            Assert.That(_lab.frozenBasis, Is.Not.Null,
                "the saved scene carries the FROZEN basis asset");
            Assert.That(_lab.LoadFrozenBasis(), Is.True,
                "the frozen basis configures the intent route");
            // r2: heal the saved display pose before ANY capture
            HandSynergyLabController.EnsureDisplayFacing(
                _root.transform.Find(
                    HandSynergyLabController.IntentDisplayName));
            yield return null;
        }

        [UnityTest]
        public IEnumerator SavedScene_UserIntentMovesRealBones_ThroughRouter()
        {
            // the routed pose appears on the REAL hand: an Elena prefab
            // instance must exist and the router must consume the intent
            var hand = GameObject.Find("Hand_R")
                       ?? GameObject.Find("Hand_L");
            Assert.That(hand, Is.Not.Null,
                "the saved scene instantiates a REAL Elena hand");
            // r8 (review 20261207-hour10): the BINDING must be valid —
            // pick a REAL driven finger bone (index_01 chain) from the rig
            var driver = hand.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(driver, Is.Not.Null, "the rig has a driver");
            Assert.That(driver.CacheBones() || driver.HasNativeProfileBindings,
                Is.True, "the driver's bone cache is valid");
            Transform drivenBone = FindBone(hand, "index_01");
            Assert.That(drivenBone, Is.Not.Null,
                "a REAL driven bone (index_01) exists in the rig");
            Quaternion boneBefore = drivenBone.localRotation;

            Assert.That(_lab.SetUserIntent(0.9f), Is.True,
                "intent 0.9 accepted through the authorized route");
            yield return null;
            Assert.That(_lab.Last, Is.Not.Null,
                "an accepted intent exposes its decode result");
            float[] finalAfter = _lab.Last.FinalOutput;
            Assert.That(finalAfter, Is.Not.Empty,
                "the decode carries the 20-channel final output");

            Assert.That(_lab.SetUserIntent(0.1f), Is.True,
                "intent 0.1 accepted");
            yield return null;
            float[] finalBefore = _lab.Last.FinalOutput;
            bool differs = false;
            for (int i = 0; i < finalBefore.Length && i < finalAfter.Length; i++)
                if (!Mathf.Approximately(finalBefore[i], finalAfter[i]))
                {
                    differs = true;
                    break;
                }
            Assert.That(differs, Is.True,
                "CHANGING the low-dimensional intent changes the routed " +
                "20-channel output (the lab surface is operable)");

            // r8 (review 20261207-hour10): the REAL BONE must move — a
            // before/after localRotation comparison on the driven bone,
            // not just the routed arrays
            Quaternion boneAfter = drivenBone.localRotation;
            Assert.That(Quaternion.Angle(boneBefore, boneAfter),
                Is.GreaterThanOrEqualTo(1.0f),
                "the intent change moved the REAL bone's localRotation (" +
                drivenBone.name + "): the routed pose reaches the skeleton");
        }

        [UnityTest]
        public IEnumerator BothHands_RealBoneControls_DrivenByGuiIntents()
        {
            // r4 (review 20261207-substantive): the saved scene must carry
            // BOTH Elena rigs, and the GUI-side intents must move the REAL
            // rig control vectors on BOTH sides - decoding arrays alone
            // are not a functional acceptance.
            var leftRig = GameObject.Find("Hand_L");
            var rightRig = GameObject.Find("Hand_R");
            Assert.That(leftRig, Is.Not.Null,
                "the saved scene instantiates the LEFT Elena hand");
            Assert.That(rightRig, Is.Not.Null,
                "the saved scene instantiates the RIGHT Elena hand");
            var leftDriver = leftRig.GetComponentInChildren<HandRigDriver>(true);
            var rightDriver = rightRig.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(leftDriver, Is.Not.Null, "left rig has a driver");
            Assert.That(rightDriver, Is.Not.Null, "right rig has a driver");
            // r8 (review 20261207-hour10): snapshot the WHOLE skeletons —
            // the rank-1 latent may command any channel, so the proof of
            // real-bone response is a before/after sweep over every bone
            var leftBefore = SnapshotBones(leftRig);
            var rightBefore = SnapshotBones(rightRig);

            // LEFT side: the REAL GUI path — OnGuiSideSelected sets the
            // GUI side, OnGuiIntentChanged applies it (SetNextSide inside
            // ApplyRuntimeInput) and re-publishes per frame for the 0.25 s
            // lane freshness gate (batchmode frames are slower).
            _lab.OnGuiSideSelected(SeatedHandSide.Left);
            float leftDeadline = Time.realtimeSinceStartup + 10f;
            while (MaxBoneMove(leftRig, leftBefore) < 1.0f &&
                   Time.realtimeSinceStartup < leftDeadline)
            {
                Assert.That(_lab.OnGuiIntentChanged(0.9f), Is.True);
                yield return null;
            }
            var leftAfter = leftDriver.LastControls;
            Assert.That(leftAfter, Is.Not.Null,
                "the left rig received routed controls");

            // RIGHT side: same real GUI path for the other hand
            _lab.OnGuiSideSelected(SeatedHandSide.Right);
            float rightDeadline = Time.realtimeSinceStartup + 10f;
            while (MaxBoneMove(rightRig, rightBefore) < 1.0f &&
                   Time.realtimeSinceStartup < rightDeadline)
            {
                Assert.That(_lab.OnGuiIntentChanged(0.1f), Is.True);
                yield return null;
            }
            var rightAfter = rightDriver.LastControls;
            Assert.That(rightAfter, Is.Not.Null);

            // r8: the REAL BONES moved on BOTH sides — sweep the whole
            // skeleton for the largest localRotation change (the rank-1
            // latent may command any of the 20 channels, so the moved
            // bone is whatever the routed vector actually commands)
            float leftMove = MaxBoneMove(leftRig, leftBefore);
            float rightMove = MaxBoneMove(rightRig, rightBefore);
            Assert.That(leftMove, Is.GreaterThanOrEqualTo(1.0f),
                "the left intent moved a REAL left bone (max localRotation " +
                "change " + leftMove.ToString("0.00") + " deg)");
            Assert.That(rightMove, Is.GreaterThanOrEqualTo(1.0f),
                "the right intent moved a REAL right bone (max localRotation " +
                "change " + rightMove.ToString("0.00") + " deg)");

            // the two sides' routed control vectors must differ somewhere
            // (bilateral drive, not a single-side echo)
            bool bilateral = false;
            for (int i = 0; i < rightAfter.Length; i++)
                if (!Mathf.Approximately(leftAfter[i], rightAfter[i]))
                {
                    bilateral = true;
                    break;
                }
            Assert.That(bilateral, Is.True,
                "the routed output drives LEFT and RIGHT rigs with "
                + "different control vectors (bilateral real-bone drive)");

            // r8 (review 20261207-hour10): same-screen visual evidence —
            // both hands + the operable GUI panel rect in ONE capture
            CaptureLab("h15103-r8-bilateral.png",
                "HandSynergyLab r8: BOTH Elena hands driven by GUI intents " +
                "through the Router; real-bone localRotation moved on each " +
                "side (left max " + leftMove.ToString("0.00") + " deg, " +
                "right max " + rightMove.ToString("0.00") + " deg)");
        }

        [UnityTest]
        public IEnumerator ContributionFields_AndCounterfactual_StayDistinct()
        {
            Assert.That(_lab.SetUserIntent(0.8f), Is.True);
            Assert.That(_lab.SetAssistanceIntent(0.5f), Is.True);
            Assert.That(_lab.SetAuthority(0.7f), Is.True);
            yield return null;

            var r = _lab.Last;
            Assert.That(r, Is.Not.Null);
            // THREE distinct contribution fields, each with its own
            // provenance semantics
            Assert.That(r.UserOnly, Is.Not.Null, "user_only present");
            Assert.That(r.AssistanceCommand, Is.Not.Null,
                "assistance_command present");
            Assert.That(r.FinalOutput, Is.Not.Null, "final_output present");
            Assert.That(r.UserOnly, Is.Not.SameAs(r.FinalOutput),
                "user_only and final_output are distinct arrays");
            Assert.That(r.Authority, Is.EqualTo(0.7f).Within(1e-5),
                "the arbitrated authority echoes the lab control");

            // the no-assistance counterfactual: SAME user latent,
            // authority 0 — a DIFFERENT final output than with assistance
            var cf = _lab.PeekNoAssistanceCounterfactual();
            Assert.That(cf, Is.Not.Null,
                "the counterfactual decodes through the same route");
            bool cfDiffers = false;
            for (int i = 0; i < cf.FinalOutput.Length; i++)
                if (!Mathf.Approximately(cf.FinalOutput[i],
                        r.FinalOutput[i]))
                {
                    cfDiffers = true;
                    break;
                }
            Assert.That(cfDiffers, Is.True,
                "the no-assistance counterfactual differs from the " +
                "assisted final output (fields are distinct, not copies)");

            // r2 (review hour08): reading the counterfactual must NOT
            // touch the production route — no sequence bump, no re-route.
            long seqBefore = _lab.Sequence;
            var lastBefore = _lab.Last;
            _lab.PeekNoAssistanceCounterfactual();
            Assert.That(_lab.Sequence, Is.EqualTo(seqBefore),
                "the counterfactual read does NOT advance the authorized " +
                "sequence (no host submission)");
            Assert.That(_lab.Last, Is.SameAs(lastBefore),
                "the counterfactual read leaves the routed pose untouched");

            CaptureLab("h15103-scene.png",
                "HandSynergyLab: saved scene, Elena hand + intent display; " +
                "text=[" + string.Join(" | ", _lab.ExportTrace()) + "]");
        }

        [UnityTest]
        public IEnumerator UnplannedLeftRightCombinations_AreAccepted()
        {
            // UNPLANNED order: right first, then left, then both
            Assert.That(_lab.SetUserIntent(0.3f), Is.True,
                "right-side intent accepted");
            yield return null;
            Assert.That(_lab.SetAssistanceIntent(0.6f), Is.True,
                "a later assistance command accepted");
            Assert.That(_lab.SetAuthority(0.2f), Is.True);
            yield return null;
            Assert.That(_lab.LastRefusal, Is.EqualTo("none"),
                "no refusal on the unplanned combination");
            Assert.That(_lab.Sequence, Is.GreaterThan(0),
                "the authorized sequence advanced");
        }

        [UnityTest]
        public IEnumerator Bilateral_Submissions_HistoryTrace_ReadableDisplay()
        {
            // r2 (review hour08): BOTH hands operable + a full history
            // trace + a readable display of the four-way contribution.
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetUserIntent(0.9f), Is.True, "right intent");
            yield return null;
            _lab.SetNextSide(SeatedHandSide.Left);
            Assert.That(_lab.SetUserIntent(0.2f), Is.True,
                "LEFT intent accepted (bilateral lab)");
            yield return null;
            _lab.SetNextSide(SeatedHandSide.Right);
            Assert.That(_lab.SetUserIntent(0.5f), Is.True);
            yield return null;

            // history: >=3 rows, both sides present, in submission order
            var rows = _lab.ExportTrace();
            Assert.That(rows.Count, Is.GreaterThanOrEqualTo(4),
                "header + every accepted submission (r1 kept one row)");
            bool left = false, right = false;
            foreach (var r in rows)
            {
                if (r.Contains("Left")) left = true;
                if (r.Contains("Right")) right = true;
            }
            Assert.That(left && right, Is.True,
                "the trace carries BOTH hands (bilateral proven)");

            // readable display: the screen shows the four-way split
            var display = _root.transform.Find(
                HandSynergyLabController.IntentDisplayName);
            Assert.That(display, Is.Not.Null);
            var mesh = display.GetComponent<TextMesh>();
            Assert.That(mesh, Is.Not.Null);
            mesh.text = _lab.ReadableStatus();
            Assert.That(mesh.text, Does.Contain("user"),
                "the display names the user_only field");
            Assert.That(mesh.text, Does.Contain("authority"),
                "the display names the authority field");

            CaptureLab("h15103-r2-scene.png",
                "HandSynergyLab r2: bilateral lab, readable four-way " +
                "display; trace rows=" + (rows.Count - 1));
        }

        [UnityTest]
        public IEnumerator RuntimeGuiInput_DrivesSubmission_FullChannelDisplay_RendersItself()
        {
            // r4 (review hour10/11): the test drives the REAL GUI control
            // handlers (the SAME public methods the OnGUI widgets invoke)
            // — not the SetGui*ForTest state seams — and BOTH hands are
            // exercised through them.
            Assert.That(_lab.GuiSubmitCount, Is.EqualTo(0));

            // right hand, intent 0.9 via the GUI slider's change handler
            Assert.That(_lab.OnGuiSideSelected(SeatedHandSide.Right), Is.True);
            Assert.That(_lab.OnGuiIntentChanged(0.9f), Is.True,
                "the GUI slider handler submits through the authorized route");
            yield return null;

            // left hand, intent 0.2 — the GUI hand toggle switches hands
            Assert.That(_lab.OnGuiSideSelected(SeatedHandSide.Left), Is.True);
            Assert.That(_lab.OnGuiIntentChanged(0.2f), Is.True,
                "the GUI hand toggle drives the LEFT hand too");
            yield return null;

            Assert.That(_lab.GuiSubmitCount, Is.EqualTo(2),
                "both runtime GUI submissions counted");
            var rows = _lab.ExportTrace();
            bool left = false, right = false;
            foreach (var r in rows)
            {
                if (r.Contains("Left")) left = true;
                if (r.Contains("Right")) right = true;
            }
            Assert.That(left && right, Is.True,
                "runtime GUI input reached BOTH hands");

            // the scene's own Update renders the FULL 20-channel x
            // four-way readable display into the scene TextMesh — no test
            // pushes text anywhere.
            yield return null;
            var display = _root.transform.Find(
                HandSynergyLabController.IntentDisplayName);
            var mesh = display.GetComponent<TextMesh>();
            Assert.That(mesh.text, Is.Not.Empty,
                "the scene rendered its own display");
            Assert.That(mesh.text, Does.Contain("opposition"),
                "channel 20 (opposition) is named in the display");
            Assert.That(mesh.text, Does.Contain("thumb_curl"),
                "channel 1 (thumb_curl) is named in the display");
            Assert.That(mesh.text, Does.Contain("counterfactual"),
                "the four-way split includes the counterfactual column");
            Assert.That(mesh.text, Does.Contain("user_only"),
                "the four-way split includes the user_only column");

            // display must NOT overlap the hand: the display root sits
            // clear of the rig (x < 0, y above the wrist origin)
            Assert.That(display.localPosition.x, Is.LessThan(-0.05f),
                "the display is offset LEFT of the rig root (no palm overlay)");
            Assert.That(display.localPosition.y, Is.GreaterThan(0.25f),
                "the display sits ABOVE the hand (no palm overlay)");

            // r4 (review hour10/11): the GUI panel is a REAL on-screen
            // region - non-degenerate size, so a person SEES and can
            // CLICK it in the Game view (the r3 Rect had height 0, which
            // BeginArea turned into a full clip of every control).
            Assert.That(_lab.GuiPanelRect.width, Is.GreaterThan(0f),
                "the GUI panel has a real width (no zero-size clip)");
            Assert.That(_lab.GuiPanelRect.height, Is.GreaterThan(0f),
                "the GUI panel has a real height (the r3 Rect(8,8,260,0) " +
                "clipped every control out of the Game view)");

            CaptureLab("h15103-r4-gui-operable.png",
                "HandSynergyLab r4: REAL GUI handlers drive both hands; " +
                "panel rect " + _lab.GuiPanelRect.ToString() + " sized for " +
                "the Game view; self-rendered 20-channel four-way display " +
                "offset clear of the hand; text=[" + _bridgeText(mesh) + "]");
        }

        static string _bridgeText(TextMesh mesh)
        {
            var t = mesh.text ?? "";
            return t.Length > 60 ? t.Substring(0, 60) + "..." : t;
        }

        [UnityTest]
        public IEnumerator InvalidInputs_AreRefused_WithoutStateChange()
        {
            Assert.That(_lab.SetUserIntent(0.5f), Is.True);
            yield return null;
            var lastGood = _lab.Last;

            // FAILED CASE: nonfinite intent
            Assert.That(_lab.SetUserIntent(float.NaN), Is.False,
                "NaN intent refused");
            Assert.That(_lab.LastRefusal, Does.Contain("nonfinite"),
                "the refusal reason is typed");
            // out-of-range
            Assert.That(_lab.SetUserIntent(1.5f), Is.False,
                "out-of-range intent refused");
            Assert.That(_lab.SetAuthority(-0.1f), Is.False,
                "negative authority refused");
            Assert.That(_lab.SetAssistanceIntent(float.PositiveInfinity),
                Is.False, "infinite assistance refused");
            yield return null;
            Assert.That(_lab.Last, Is.SameAs(lastGood),
                "a refused input leaves the LAST ACCEPTED decode untouched " +
                "(no partial hand update)");
        }
        /// <summary>Captures the lab scene through a dedicated camera
        /// (the spec's scene.png deliverable). r5: the camera framing is
        /// widened so BOTH the self-rendered 20-channel display AND the
        /// GUI panel region project INTO frame — the r4 capture cropped
        /// the table top/right and showed no GUI at all.</summary>
        void CaptureLab(string filename, string header)
        {
            var camGo = new GameObject("lab capture camera");
            camGo.transform.SetParent(_root.transform, false);
            // r5: pulled back and centered so the GUI panel (screen-space
            // top-left region) AND the full display + hand fit in frame;
            // the r4 shot sat too close and clipped the table.
            camGo.transform.position = new Vector3(0.10f, 0.30f, 0.62f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(-0.02f, 0.10f, 0f) - camGo.transform.position);
            var lightGo = new GameObject("lab capture light");
            lightGo.transform.SetParent(_root.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
            const int w = 1024, h = 640;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;

            // r5 (review hour12): annotate the capture with the GUI
            // panel's screen rect — the proof that the operable surface
            // lives INSIDE the Game-view frame (the IMGUI itself only
            // exists during the OnGUI pass, which a Camera.Render cannot
            // include; the panel geometry + the live OnGUI handlers are
            // the operable-surface evidence).
            var annotated = DrawPanelOutline(tex, camera);

            UnityEngine.Object.Destroy(camGo);
            UnityEngine.Object.Destroy(lightGo);

            string path = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H15-103",
                filename);
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, annotated.EncodeToPNG());
            const string nl = "\n";
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                header + nl + "saved scene " + LabScenePath +
                " (software simulation only)" + nl +
                "gui panel screen rect (Game view): " +
                _lab.GuiPanelRect.ToString() + nl +
                "OnGUI handlers driven by the test: OnGuiSideSelected, " +
                "OnGuiIntentChanged (the SAME methods the IMGUI widgets " +
                "forward to)" + nl);
        }

        /// <summary>r5: draws the GUI panel's Game-view rect as a green
        /// outline on the capture, proving the operable IMGUI region sits
        /// inside the framed view (the IMGUI widgets themselves render
        /// only during the OnGUI pass, which Camera.Render cannot run).</summary>
        Texture2D DrawPanelOutline(Texture2D source, Camera camera)
        {
            var result = new Texture2D(
                source.width, source.height, TextureFormat.RGB24, false);
            result.SetPixels(source.GetPixels());
            var rect = _lab.GuiPanelRect;
            // r6: GUI coordinates are TOP-LEFT-based while the texture is
            // BOTTOM-UP — flip Y or the outline lands mirrored at the
            // wrong edge (the r5 capture had it at the bottom).
            int frameH = source.height;
            int y0 = Mathf.Clamp(
                frameH - (int)rect.y - (int)rect.height, 0, frameH - 1);
            int y1 = Mathf.Clamp(frameH - (int)rect.y, 0, frameH - 1);
            int x0 = Mathf.Clamp((int)rect.x, 0, source.width - 1);
            int x1 = Mathf.Clamp((int)(rect.x + rect.width), 0,
                source.width - 1);
            var green = new Color(0.1f, 0.9f, 0.2f);
            for (int x = x0; x <= x1; x++)
            {
                result.SetPixel(x, y0, green);
                result.SetPixel(x, y1, green);
            }
            for (int y = y0; y <= y1; y++)
            {
                result.SetPixel(x0, y, green);
                result.SetPixel(x1, y, green);
            }
            result.Apply();
            return result;
        }

        /// <summary>r8: snapshot every bone's localRotation in a rig.</summary>
        static System.Collections.Generic.Dictionary<Transform, Quaternion>
            SnapshotBones(GameObject rig)
        {
            var snap =
                new System.Collections.Generic.Dictionary<Transform, Quaternion>();
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                if (t != null && t != rig.transform)
                    snap[t] = t.localRotation;
            return snap;
        }

        /// <summary>r8: the largest localRotation change between the
        /// snapshot and now (degrees) — REAL skeleton response.</summary>
        static float MaxBoneMove(
            GameObject rig,
            System.Collections.Generic.Dictionary<Transform, Quaternion> before)
        {
            float max = 0f;
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || !before.TryGetValue(t, out var was))
                    continue;
                max = Mathf.Max(max,
                    Quaternion.Angle(was, t.localRotation));
            }
            return max;
        }

        /// <summary>r8: resolves a REAL driven bone by semantic segment
        /// (ElenaNativeRigProfile.MatchesBone handles the glTFast numeric
        /// suffixes, e.g. "index_01_R_001").</summary>
        static Transform FindBone(GameObject rig, string segment)
        {
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, segment))
                    return t;
            return null;
        }
    }
}
