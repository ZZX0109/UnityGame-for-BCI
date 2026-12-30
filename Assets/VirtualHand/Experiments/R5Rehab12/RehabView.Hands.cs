using System;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.Rehab
{
    public sealed partial class RehabView
    {
        // The main R5 camera intentionally has cullingMask=0. Render only the
        // requested anatomical view into the same logical canvas as its marks.
        const int HandLayer = 30;
        Camera handCamera;
        Light handLight;
        HandModel handLeft, handRight;
        RehabHandRigs handRigs;
        HandFrame[] handFrames;
        int handSlot;
        bool handError;

        sealed class HandModel
        {
            readonly HandRigDriver driver;
            readonly SkinnedMeshRenderer mesh;
            readonly Transform pivot;
            readonly Material portrait;
            public bool UsesSceneLight => !portrait;
            readonly float[] controls = new float[20];

            public HandModel(HandRigDriver prefab, Transform stage, int side)
            {
                pivot = new GameObject(side < 0 ? "R5 left hand" : "R5 right hand").transform;
                pivot.SetParent(stage, false);
                pivot.localPosition = Vector3.forward * 2.5f;
                driver = Instantiate(prefab, pivot, false);
                mesh = driver.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (!mesh || !mesh.sharedMesh || !mesh.sharedMaterial ||
                    driver.IsMirrored != (side < 0) || !driver.HasNativeProfileBindings ||
                    !HandRigDriver.IsValidControlArray(driver.ProfileOpen) ||
                    !HandRigDriver.IsValidControlArray(driver.ProfileFist))
                    throw new InvalidOperationException("Elena prefab does not match its side or control profile.");

                mesh.gameObject.layer = HandLayer;
                mesh.enabled = false;
                mesh.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mesh.receiveShadows = false;
                mesh.updateWhenOffscreen = true;
                driver.SetControls(driver.ProfileOpen);

                // Use each prefab's authored scale (including the mirrored left
                // hierarchy) and find the anatomical plane once in its open pose.
                var bones = driver.GetComponentsInChildren<Transform>(true);
                Vector3 Point(string key)
                {
                    foreach (var bone in bones)
                        if (ElenaNativeRigProfile.MatchesBone(bone.name, key))
                            return pivot.InverseTransformPoint(bone.position);
                    throw new InvalidOperationException("Missing Elena landmark " + key);
                }
                var wrist = Point("hand.R_02");
                var up = Point("middle_01") - wrist;
                var cross = Point("pinky_01") - Point("index_01");
                var normal = Vector3.Cross(cross, up) * -side;
                float length = Vector3.Distance(wrist, Point("middle_03.R_end"));
                if (!(normal.sqrMagnitude > 1e-12f && length > 1e-4f))
                    throw new InvalidOperationException("Invalid Elena reference frame.");
                var frame = Quaternion.Inverse(Quaternion.LookRotation(normal, up));
                var hand = driver.transform;
                hand.localScale *= 1f / length;
                hand.localRotation = frame * hand.localRotation;
                hand.localPosition = -(frame * (wrist + up * .56f)) / length;

                // The portrait camera filters meshes, not lights. A desk light
                // left in the scene can otherwise clip the hand highlights.
                // Use the shared view-space shader on the portrait clone only.
                var original = mesh.sharedMaterial;
                var texture = original.HasProperty("baseColorTexture")
                    ? original.GetTexture("baseColorTexture") : null;
                var studio = Resources.Load<Shader>("BWearStudio");
                if (texture && studio && studio.isSupported)
                {
                    portrait = new Material(studio) { name = "R5 Elena portrait" };
                    portrait.SetTexture("_Skin", texture);
                    mesh.sharedMaterial = portrait;
                }
            }

            public void Release()
            {
                if (portrait) Destroy(portrait);
            }

            public void Render(Camera camera, Quaternion orientation, float closed)
            {
                var a = driver.ProfileOpen;
                var b = driver.ProfileFist;
                for (int i = 0; i < controls.Length; ++i)
                    controls[i] = Mathf.Lerp(a[i], b[i], closed);
                driver.SetControls(controls);
                pivot.localRotation = orientation;
                mesh.enabled = true;
                try { camera.Render(); }
                finally { mesh.enabled = false; }
            }
        }

        sealed class HandFrame
        {
            public RenderTexture image;
            public int side;
            public Quaternion rotation;
            public float closed;
        }

        void BeginHands(bool repaint)
        {
            handSlot = 0;
            canvas.HandModels = false;
            if (handError || !repaint || Current.Locked || Current.Missing ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            bool requested = Current is Mirror ||
                Current is Matching match && !match.Hidden && match.State != "ready" ||
                Current is TerminalHand terminal && terminal.Model == 0 ||
                Current is Imagery imagery && imagery.Condition != "imagine";
            if (!requested) return;
            if (!handRigs)
            {
                handRigs = Resources.Load<RehabHandRigs>("RehabHandRigs");
                if (!handRigs || !handRigs.left || !handRigs.right)
                {
                    HandFailure("Missing RehabHandRigs prefab reference.");
                    return;
                }
            }
            canvas.HandModels = true;
        }

        void CreateHandStage()
        {
            var stage = new GameObject("R5 anatomical illustrations");
            stage.transform.SetParent(transform, false);
            stage.transform.localPosition = Vector3.up * 8f;
            handCamera = stage.AddComponent<Camera>();
            handCamera.enabled = false;
            handCamera.stereoTargetEye = StereoTargetEyeMask.None;
            handCamera.orthographic = true;
            handCamera.orthographicSize = .95f;
            handCamera.nearClipPlane = .05f;
            handCamera.farClipPlane = 5f;
            handCamera.clearFlags = CameraClearFlags.SolidColor;
            handCamera.backgroundColor = Color.clear;
            handCamera.cullingMask = 1 << HandLayer;
            handCamera.allowHDR = false;
            handCamera.allowMSAA = false;
            handCamera.useOcclusionCulling = false;
            handFrames = new[] { new HandFrame(), new HandFrame(), new HandFrame() };
            var lamp = new GameObject("R5 hand light");
            lamp.transform.SetParent(stage.transform, false);
            lamp.transform.localRotation = Quaternion.Euler(26f, -28f, 0f);
            handLight = lamp.AddComponent<Light>();
            handLight.type = LightType.Directional;
            handLight.cullingMask = handCamera.cullingMask;
            handLight.intensity = .83f;
            handLight.enabled = false;
        }

        void PaintHand(Canvas.Mark mark, float x, float y)
        {
            var image = RenderHand(mark);
            if (!image) return;
            float size = (float)mark.W * 2f * handCamera.orthographicSize;
            var old = GUI.color;
            try
            {
                GUI.color = mark.Tint == Canvas.White ? Color.white :
                    Color.Lerp(Color.white, ColorOf(mark.Tint), .66f);
                GUI.DrawTexture(new Rect(x - size * .5f, y - size * .5f, size, size),
                    image, ScaleMode.StretchToFill, true);
            }
            finally { GUI.color = old; }
        }

        RenderTexture RenderHand(Canvas.Mark mark)
        {
            if (!canvas.HandModels || handError || Current.Missing || Current.Locked ||
                Current is Matching m && (m.Hidden || m.State == "ready")) return null;
            var q = mark.Rotation;
            var rotation = new Quaternion(q.X, q.Y, q.Z, q.W);
            float closed = (float)mark.H;
            if (Math.Abs(mark.Side) != 1 || !float.IsFinite(closed) ||
                !(Math.Abs(Quaternion.Dot(rotation, rotation) - 1f) < .001f)) return null;

            try
            {
                if (!handCamera) CreateHandStage();
                var frame = handFrames[handSlot++];
                if (!frame.image)
                    frame.image = new RenderTexture(384, 384, 24, RenderTextureFormat.ARGB32)
                        { name = "R5 hand projection", filterMode = FilterMode.Bilinear };
                if (!frame.image.IsCreated() || frame.side != mark.Side ||
                    !frame.rotation.Equals(rotation) || frame.closed != closed)
                {
                    var stage = handCamera.transform;
                    if (mark.Side < 0 && handLeft == null)
                        handLeft = new HandModel(handRigs.left, stage, -1);
                    if (mark.Side > 0 && handRight == null)
                        handRight = new HandModel(handRigs.right, stage, 1);
                    var selected = mark.Side < 0 ? handLeft : handRight;
                    var active = RenderTexture.active;
                    try
                    {
                        handCamera.targetTexture = frame.image;
                        handLight.enabled = selected.UsesSceneLight;
                        selected.Render(handCamera, rotation, closed);
                    }
                    finally
                    {
                        handLight.enabled = false;
                        handCamera.targetTexture = null;
                        RenderTexture.active = active;
                    }
                    frame.side = mark.Side;
                    frame.rotation = rotation;
                    frame.closed = closed;
                }
                return frame.image;
            }
            catch (InvalidOperationException e) { HandFailure(e.Message); }
            catch (UnityException e) { HandFailure(e.Message); }
            return null;
        }

        void HandFailure(string reason)
        {
            handError = true;
            warn = "手部模型不可用 · 当前为示意图";
            Debug.LogWarning("[R5] " + reason, this);
            ReleaseHands();
        }

        void ReleaseHands()
        {
            if (handCamera) Destroy(handCamera.gameObject);
            handCamera = null;
            if (handFrames != null)
            {
                foreach (var frame in handFrames)
                    if (frame.image) { frame.image.Release(); Destroy(frame.image); }
            }
            handFrames = null;
            handLeft?.Release();
            handRight?.Release();
            handLeft = handRight = null;
        }
    }
}
