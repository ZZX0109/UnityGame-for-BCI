#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;
using UnityEngine.XR;

namespace Neuralife.Rendering
{
    // Apply before XR creates the eye buffers. Do not change the desktop quality tier.
    static class NeuralifeVrRendering
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Initialize()
        {
            switch (Application.identifier)
            {
                case "com.neuralife.eyetrackinglab":
                case "com.neuralife.eyetrackinglab.check":
                case "com.neuralife.barehandfreedomlab":
                case "com.neuralife.barehandfreedomlab.dualarms":
                case "com.neuralife.barehandfreedomlab.contact":
                case "com.neuralife.barehandfreedomlab.cup":
                case "com.neuralife.barehandfreedomlab.training":
                case "com.neuralife.rehabglove.vr":
                case "com.neuralife.inspireg2":
                case "com.neuralife.wheelchair.vr":
                    break;
                default: return;
            }
            QualitySettings.antiAliasing = 4;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            // The XR splash camera renders before the first scene has any UI.
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, mode) =>
            {
                Camera.onPreCull -= ConfigureView;
                Camera.onPreCull += ConfigureView;
            };
        }

        // A single startup pass also catches panels created by Start, including the glove HUD.
        static void ConfigureView(Camera view)
        {
            if (view.cameraType != CameraType.Game || !view.stereoEnabled || !XRSettings.isDeviceActive) return;
            Camera.onPreCull -= ConfigureView;
            view.allowMSAA = true;
            int panels = 0;
            foreach (var canvas in Object.FindObjectsOfType<Canvas>(true))
            {
                if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.WorldSpace) continue;
                // Increase dynamic font atlas density without moving any controls or hit boxes.
                canvas.scaleFactor = Mathf.Max(canvas.scaleFactor, 2f);
                panels++;
            }
            var eye = XRSettings.eyeTextureDesc;
            Debug.Log($"[NL-VR] MSAA request={QualitySettings.antiAliasing} descriptor={eye.msaaSamples} " +
                      $"view={eye.width}x{eye.height} worldCanvases={panels} cameraMSAA={view.allowMSAA}");
        }
    }
}
#endif
