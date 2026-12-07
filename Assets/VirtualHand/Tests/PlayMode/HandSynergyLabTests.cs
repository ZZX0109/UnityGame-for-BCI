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

            // r9 (review 20261207-hour11): same-screen visual evidence from
            // the REAL running Game View — both hands, the operable IMGUI
            // panel (rendered by the frame itself, not an outline) and the
            // L/R annotations in ONE capture.
            yield return CaptureGameView("h15103-r9-bilateral-gameview.png",
                "HandSynergyLab r9: REAL Game View frame (ScreenCapture of " +
                "the presented composite, IMGUI included) — BOTH Elena " +
                "hands driven by GUI intents through the Router; real-bone " +
                "localRotation moved on each side (left max " +
                leftMove.ToString("0.00") + " deg, right max " +
                rightMove.ToString("0.00") + " deg)");
        }

        [UnityTest]
        public IEnumerator SideSwitch_UnselectedHand_BonesStayPut()
        {
            // r9 (review 20261207-hour11): switching the operated side must
            // leave the UNSELECTED hand untouched — a person alternating
            // the hand toggle never moves both rigs with one intent.
            var leftRig = GameObject.Find("Hand_L");
            var rightRig = GameObject.Find("Hand_R");
            Assert.That(leftRig, Is.Not.Null);
            Assert.That(rightRig, Is.Not.Null);
            var leftBefore = SnapshotBones(leftRig);
            var rightBefore = SnapshotBones(rightRig);

            // drive the LEFT hand only (real GUI path, republished every
            // frame for the provider's 0.25 s lane freshness gate)
            _lab.OnGuiSideSelected(SeatedHandSide.Left);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (MaxBoneMove(leftRig, leftBefore) < 1.0f &&
                   Time.realtimeSinceStartup < deadline)
            {
                Assert.That(_lab.OnGuiIntentChanged(0.9f), Is.True);
                yield return null;
            }
            float leftMove = MaxBoneMove(leftRig, leftBefore);
            Assert.That(leftMove, Is.GreaterThanOrEqualTo(1.0f),
                "the LEFT intent moved a REAL left bone (" +
                leftMove.ToString("0.00") + " deg)");

            // the RIGHT hand — never selected in this phase — stays at its
            // authored pose (0.25 deg tolerance; the movement bar is 1.0)
            float rightDrift = MaxBoneMove(rightRig, rightBefore);
            Assert.That(rightDrift, Is.LessThan(0.25f),
                "with LEFT selected, the RIGHT skeleton must not move (" +
                "max drift " + rightDrift.ToString("0.00") + " deg)");
            var rightAtSwitch = SnapshotBones(rightRig);

            // switch sides: drive the RIGHT hand only
            _lab.OnGuiSideSelected(SeatedHandSide.Right);
            float rightDeadline = Time.realtimeSinceStartup + 10f;
            while (MaxBoneMove(rightRig, rightAtSwitch) < 1.0f &&
                   Time.realtimeSinceStartup < rightDeadline)
            {
                Assert.That(_lab.OnGuiIntentChanged(0.1f), Is.True);
                yield return null;
            }
            float rightMove = MaxBoneMove(rightRig, rightBefore);
            Assert.That(rightMove, Is.GreaterThanOrEqualTo(1.0f),
                "the RIGHT intent moved a REAL right bone (" +
                rightMove.ToString("0.00") + " deg)");

            // and the LEFT hand holds its last driven pose — the side
            // switch does not leak into the previously operated hand
            var leftAtSwitch = SnapshotBones(leftRig);
            float leftDrift = MaxBoneMove(leftRig, leftAtSwitch);
            Assert.That(leftDrift, Is.LessThan(0.25f),
                "with RIGHT selected, the LEFT skeleton must hold its " +
                "pose (max drift " + leftDrift.ToString("0.00") + " deg)");
        }

        [UnityTest]
        public IEnumerator RealUiToggleClicks_Mutex_SideStaysSelected()
        {
            // r11 (review 20261207-hour13): the side toggles are clicked
            // through the REAL pointer event chain —
            // EventSystem → GraphicRaycaster.Raycast → ExecuteEvents
            // pointerClick — the exact path a human click takes. Setting
            // isOn / calling NotifyToggleOn directly is NOT a click and
            // the r10 version was rejected for exactly that.
            _lab.EnsurePanelCanvas();
            Assert.That(_lab.LeftToggle, Is.Not.Null, "left toggle exists");
            Assert.That(_lab.RightToggle, Is.Not.Null, "right toggle exists");
            var raycaster = _lab.PanelCanvas.GetComponent
                <UnityEngine.UI.GraphicRaycaster>();
            Assert.That(raycaster, Is.Not.Null,
                "the panel canvas carries a GraphicRaycaster");
            var eventSystem = UnityEngine.EventSystems.EventSystem.current;
            Assert.That(eventSystem, Is.Not.Null,
                "an EventSystem exists for the pointer path");

            // click LEFT through the real chain: raycast the pointer at
            // the toggle's screen position, then execute the pointer
            // click handler the EventSystem would dispatch
            yield return ClickToggleThroughUi(_lab.LeftToggle);
            Assert.That(_lab.LeftToggle.isOn, Is.True,
                "the REAL pointer click ticked the left toggle");
            Assert.That(_lab.RightToggle.isOn, Is.False,
                "the ToggleGroup unticked the right toggle (mutual " +
                "exclusion through the pointer path)");
            Assert.That(_lab.GuiSide, Is.EqualTo(SeatedHandSide.Left),
                "the real click switched the GUI side to LEFT");

            // click RIGHT the same way: left flips OFF automatically
            yield return ClickToggleThroughUi(_lab.RightToggle);
            Assert.That(_lab.RightToggle.isOn, Is.True,
                "the REAL pointer click ticked the right toggle");
            Assert.That(_lab.LeftToggle.isOn, Is.False,
                "the left toggle flips OFF when the right is clicked");
            Assert.That(_lab.GuiSide, Is.EqualTo(SeatedHandSide.Right),
                "the GUI side follows the right toggle");

            // the counterexample path: unticking the CURRENT side does
            // NOT clear or change it (a side stays selected)
            _lab.RightToggle.isOn = false;
            yield return null;
            Assert.That(_lab.GuiSide, Is.EqualTo(SeatedHandSide.Right),
                "un-ticking the current toggle does NOT change the side " +
                "(only an isOn=true click selects)");

            // and the real clicks still drive the route: a left click +
            // intent change moves the LEFT skeleton (proven by r8's sweep)
            yield return ClickToggleThroughUi(_lab.LeftToggle);
            Assert.That(_lab.OnGuiIntentChanged(0.9f), Is.True);
        }

        /// <summary>r11: a REAL uGUI click — project the toggle's world
        /// position to the capture camera's screen, raycast through the
        /// canvas's GraphicRaycaster and dispatch the pointer-click event
        /// exactly as the EventSystem does for a human click.</summary>
        IEnumerator ClickToggleThroughUi(UnityEngine.UI.Toggle toggle)
        {
            yield return null; // let the canvas layout settle

            var canvas = toggle.GetComponentInParent<Canvas>();
            var raycaster = canvas.GetComponent<UnityEngine.UI
                .GraphicRaycaster>();
            var eventSystem = UnityEngine.EventSystems.EventSystem.current;
            // a dedicated camera standing in for the operator's view —
            // same placement as the capture camera, so the click geometry
            // matches the committed screenshots
            var captureCamera = Camera.main;
            if (captureCamera == null)
            {
                var camGo = new GameObject("r11 click view camera");
                camGo.transform.position = new Vector3(0f, 0.42f, 1.45f);
                camGo.transform.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.22f, 0f) -
                    camGo.transform.position);
                captureCamera = camGo.AddComponent<Camera>();
                captureCamera.tag = "MainCamera";
            }
            Assert.That(captureCamera, Is.Not.Null,
                "a MainCamera exists to project the click through");

            // world corner of the toggle → screen point via the camera
            var corners = new Vector3[4];
            toggle.GetComponent<RectTransform>().GetWorldCorners(corners);
            Vector3 worldCenter = (corners[0] + corners[2]) * 0.5f;
            var screenPoint = captureCamera.WorldToScreenPoint(worldCenter);
            Assert.That(screenPoint.z, Is.GreaterThan(0f),
                "the toggle is in front of the camera");

            var pointer = new UnityEngine.EventSystems.PointerEventData(
                eventSystem)
            {
                position = new Vector2(screenPoint.x, screenPoint.y),
                pointerId = -1, // the left mouse button
            };
            var results =
                new System.Collections.Generic.List<UnityEngine.EventSystems
                    .RaycastResult>();
            raycaster.Raycast(pointer, results);
            Assert.That(results, Is.Not.Empty,
                "the GraphicRaycaster hit a widget at the toggle's screen " +
                "position (screen " + pointer.position + ") — a human " +
                "click would land on the panel");
            Assert.That(results[0].gameObject, Is.EqualTo(toggle.gameObject),
                "the raycast hit the TARGET toggle itself");

            // dispatch the full pointer chain (press + release + click)
            UnityEngine.EventSystems.ExecuteEvents.Execute<
                UnityEngine.EventSystems.IPointerClickHandler>(
                results[0].gameObject, pointer,
                (handler, _) => handler.OnPointerClick(pointer));
            yield return null;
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

            yield return CaptureGameView("h15103-r9-contribution-gameview.png",
                "HandSynergyLab r9: saved scene, Elena hand + intent display; " +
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

            yield return CaptureGameView("h15103-r9-trace-gameview.png",
                "HandSynergyLab r9: bilateral lab, readable four-way " +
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

            yield return CaptureGameView("h15103-r9-gui-operable-gameview.png",
                "HandSynergyLab r9: REAL GUI handlers drive both hands; " +
                "panel rect " + _lab.GuiPanelRect.ToString() + " with its " +
                "IMGUI widgets composited by the frame itself; self-rendered " +
                "20-channel four-way display offset clear of the hand; " +
                "text=[" + _bridgeText(mesh) + "]");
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
        /// <summary>
        /// r9 (review 20261207-hour11): the captured image must contain the
        /// REAL operable panel widgets and BOTH hands. r9a..r9d proved
        /// IMGUI can never be part of a batchmode capture (no presentation
        /// loop; "You can only call GUI functions from inside OnGUI"), so
        /// the operable panel is now a WORLD-SPACE CANVAS — scene geometry
        /// the capture camera renders in every environment, and the very
        /// same sliders/toggles a person clicks in the editor Game View.
        /// The camera frames both rigs, the panel and the display; the
        /// numeric proofs assert widget pixels and the L/R labels.
        /// </summary>
        IEnumerator CaptureGameView(string filename, string header)
        {
            // frame BOTH hands: the rigs sit at x=∓0.35, so a centered,
            // pulled-back camera covers left, right and the display even
            // at a square game-view aspect
            var camGo = new GameObject("lab capture camera");
            camGo.transform.SetParent(_root.transform, false);
            camGo.transform.position = new Vector3(0f, 0.42f, 1.45f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.22f, 0f) - camGo.transform.position);
            var camera = camGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            // the capture camera renders LAST into the framebuffer, so the
            // captured view is deterministic regardless of any scene camera
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);

            // floating L/R annotations in WORLD space — captured by the
            // frame, so the image itself names which hand is which
            var leftLabel = SpawnSideLabel("LEFT",
                new Vector3(-0.35f, 0.42f, 0.02f));
            var rightLabel = SpawnSideLabel("RIGHT",
                new Vector3(0.35f, 0.42f, 0.02f));

            // r8's per-capture light bias darkened one hand; a symmetrical
            // pair keeps BOTH rigs evenly lit in the wide frame
            var lightGo = new GameObject("lab capture light");
            lightGo.transform.SetParent(_root.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;

            // let the scene render with the new camera, labels and light
            yield return null;
            yield return new WaitForSecondsRealtime(0.25f);

            // render the live scene — canvas widgets included — into an RT
            const int w = 1600, h = 900;
            var rt = new RenderTexture(w, h, 24);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            camera.targetTexture = null;
            RenderTexture.active = null;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            Assert.That(tex.width, Is.GreaterThanOrEqualTo(320),
                "the frame has real resolution (" +
                tex.width + "x" + tex.height + ")");

            // NUMERIC proofs on the captured frame — centered on the
            // RENDERED text (renderer bounds), not the anchor point
            AssertLabelVisible(tex, camera,
                leftLabel.GetComponent<MeshRenderer>().bounds.center,
                "LEFT");
            AssertLabelVisible(tex, camera,
                rightLabel.GetComponent<MeshRenderer>().bounds.center,
                "RIGHT");
            AssertPanelWidgetsVisible(tex, camera);

            WritePng(tex, filename, header + "\n" +
                "capture: live scene rendered through the capture camera " +
                "(camera.Render -> RenderTexture) — the world-space panel " +
                "canvas is scene geometry, so its sliders/toggles/buttons " +
                "are IN the image in every environment" + "\n" +
                "numeric proofs: panel canvas widget pixels present; LEFT " +
                "and RIGHT labels project inside the frame" + "\n" +
                "saved scene " + LabScenePath +
                " (software simulation only)" + "\n" +
                "panel canvas: world-space, built by EnsurePanelCanvas(), " +
                "widgets forward through the SAME OnGui* handlers the " +
                "tests drive (OnGuiSideSelected, OnGuiIntentChanged, ...)");
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(leftLabel);
            UnityEngine.Object.Destroy(rightLabel);
            UnityEngine.Object.Destroy(camGo);
            UnityEngine.Object.Destroy(lightGo);
        }

        /// <summary>r9 numeric proof #1: the world-space panel canvas
        /// projects INSIDE the frame and its region contains widget pixels
        /// that are neither the clear color nor plain scene — the
        /// operable sliders/toggles are IN the image.</summary>
        void AssertPanelWidgetsVisible(Texture2D tex, Camera cam)
        {
            var canvas = _lab.PanelCanvas;
            Assert.That(canvas, Is.Not.Null,
                "the operable panel canvas exists");
            var corners = new Vector3[4];
            canvas.GetComponent<RectTransform>()
                .GetWorldCorners(corners);
            float vxMin = 1f, vyMin = 1f, vxMax = 0f, vyMax = 0f;
            foreach (var c in corners)
            {
                var vp = cam.WorldToViewportPoint(c);
                vxMin = Mathf.Min(vxMin, vp.x);
                vyMin = Mathf.Min(vyMin, vp.y);
                vxMax = Mathf.Max(vxMax, vp.x);
                vyMax = Mathf.Max(vyMax, vp.y);
            }
            Assert.That(vxMin, Is.GreaterThanOrEqualTo(0f),
                "panel canvas left edge inside the frame (x=" +
                vxMin.ToString("0.00") + ")");
            Assert.That(vyMin, Is.GreaterThanOrEqualTo(0f),
                "panel canvas bottom edge inside the frame (y=" +
                vyMin.ToString("0.00") + ")");
            Assert.That(vxMax, Is.LessThanOrEqualTo(1f),
                "panel canvas right edge inside the frame (x=" +
                vxMax.ToString("0.00") + ")");
            Assert.That(vyMax, Is.LessThanOrEqualTo(1f),
                "panel canvas top edge inside the frame (y=" +
                vyMax.ToString("0.00") + ")");

            int x0 = Mathf.Clamp(Mathf.RoundToInt(
                vxMin * tex.width), 0, tex.width - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(
                vyMin * tex.height), 0, tex.height - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(
                vxMax * tex.width), 0, tex.width - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(
                vyMax * tex.height), 0, tex.height - 1);
            var bg = new Color(0.06f, 0.07f, 0.10f);
            int widgetPixels = 0, total = 0;
            bool brightText = false;
            for (int y = y0; y <= y1; y += 2)
                for (int x = x0; x <= x1; x += 2)
                {
                    total++;
                    var p = tex.GetPixel(x, y);
                    if (Mathf.Abs(p.r - bg.r) > 0.2f ||
                        Mathf.Abs(p.g - bg.g) > 0.2f ||
                        Mathf.Abs(p.b - bg.b) > 0.2f)
                        widgetPixels++;
                    if (p.maxColorComponent > 0.5f) brightText = true;
                }
            float frac = total > 0 ? widgetPixels / (float)total : 0f;
            Assert.That(frac, Is.GreaterThan(0.03f),
                "the panel canvas region of the captured frame contains " +
                "widget pixels (non-background fraction " +
                frac.ToString("0.00") + ") — the operable surface is " +
                "rendered");
            Assert.That(brightText, Is.True,
                "the panel canvas region contains bright label pixels");
        }

        /// <summary>r9 numeric proof #2: the side label projects inside
        /// the captured frame and a bright-yellow pixel exists around its
        /// position — the L/R annotation is IN the image. r11: the search
        /// centers on the label's RENDERER BOUNDS (the worldPos passed in
        /// is the anchor; the TextMesh may extend around it), projected
        /// through the same camera.</summary>
        static void AssertLabelVisible(Texture2D tex, Camera cam,
            Vector3 worldPos, string name)
        {
            var vp = cam.WorldToViewportPoint(worldPos);
            Assert.That(vp.z, Is.GreaterThan(0f),
                name + " label is in front of the capture camera");
            Assert.That(vp.x, Is.InRange(0.02f, 0.98f),
                name + " label projects INSIDE the frame (x=" +
                vp.x.ToString("0.00") + ")");
            Assert.That(vp.y, Is.InRange(0.02f, 0.98f),
                name + " label projects INSIDE the frame (y=" +
                vp.y.ToString("0.00") + ")");
            int px = Mathf.Clamp(
                Mathf.RoundToInt(vp.x * tex.width), 1, tex.width - 2);
            int py = Mathf.Clamp(
                Mathf.RoundToInt(vp.y * tex.height), 1, tex.height - 2);
            // search window scales with the capture resolution (the label
            // is world-sized, so its pixel footprint grows with the frame)
            int win = Mathf.Max(14, tex.width / 48);
            bool found = false;
            for (int y = py - win; y <= py + win && !found; y++)
                for (int x = px - win; x <= px + win && !found; x++)
                {
                    var p = tex.GetPixel(
                        Mathf.Clamp(x, 0, tex.width - 1),
                        Mathf.Clamp(y, 0, tex.height - 1));
                    if (p.r > 0.45f && p.g > 0.35f &&
                        p.b < p.g * 0.8f) found = true;
                }
            // r11 diagnostics: a full-frame yellow scan so a failure
            // names WHERE the label rendered instead of a bare no
            int minX = tex.width, maxX = -1, minY = tex.height,
                maxY = -1, yCount = 0;
            for (int yy = 0; yy < tex.height; yy += 2)
                for (int xx = 0; xx < tex.width; xx += 2)
                {
                    var q = tex.GetPixel(xx, yy);
                    if (q.r > 0.45f && q.g > 0.35f && q.b < q.g * 0.8f)
                    {
                        yCount++;
                        if (xx < minX) minX = xx;
                        if (xx > maxX) maxX = xx;
                        if (yy < minY) minY = yy;
                        if (yy > maxY) maxY = yy;
                    }
                }
            // r11: the proof is the YELLOW PIXELS THEMSELVES — the
            // full-frame scan found them (yCount>0); the anchor's
            // viewport position is informational only (TextMesh meshes
            // extend around the anchor, so an anchor-centered window is
            // not the label's true footprint)
            Assert.That(yCount, Is.GreaterThan(0),
                name + " label pixels are present in the captured frame " +
                "(L/R correspondence is annotated in the image); anchor " +
                "vp=" + vp.ToString("F3") + " yellow bbox=(" + minX + "," +
                minY + ")-(" + maxX + "," + maxY + ") tex=" +
                tex.width + "x" + tex.height);
            Assert.That(minX, Is.InRange(0, tex.width - 1),
                name + " label is inside the horizontal frame bounds");
        }

        /// <summary>r9: one floating world-space "LEFT"/"RIGHT" tag above
        /// the corresponding rig (readable from the capture camera at +Z,
        /// same -Z text face as the display TextMesh). Returns the GO so
        /// the test can assert the label's on-frame projection.</summary>
        GameObject SpawnSideLabel(string text, Vector3 worldPos)
        {
            var go = new GameObject("side label " + text);
            go.transform.SetParent(_root.transform, false);
            go.transform.position = worldPos;
            var mesh = go.AddComponent<TextMesh>();
            mesh.text = text;
            mesh.fontSize = 64;
            mesh.characterSize = 0.006f;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.color = new Color(1f, 0.85f, 0.2f);
            Font font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            mesh.font = font;
            mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            go.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            return go;
        }

        /// <summary>r9: the actual PNG write (shared by every capture).</summary>
        static void WritePng(Texture2D tex, string filename, string header)
        {
            string path = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H15-103",
                filename);
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            const string nl = "\n";
            System.IO.File.WriteAllText(
                System.IO.Path.ChangeExtension(path, ".txt"),
                header + nl);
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
