using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Neuralife.LowerLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class LowerLimbStanceTests
    {
        const BindingFlags Scope = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Scope).GetValue(o);

        [UnityTest]
        public IEnumerator StartCruisePauseAndStopOnMovingGrid() => Run(false);

        [UnityTest]
        public IEnumerator AlternateBodyAndChangingStrideKeepStance() => Run(true);

        static IEnumerator Run(bool alternate)
        {
            int oldRate = Time.captureFramerate;
            Time.captureFramerate = 60;
            try
            {
                yield return EditorSceneManager.LoadSceneInPlayMode(
                    "Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/NeuralifeLowerLimbLab.unity",
                    new LoadSceneParameters(LoadSceneMode.Single));
                var lab = UnityEngine.Object.FindObjectOfType<LowerLimbLab>();
                yield return null;
                void Set(string field, object value) => typeof(LowerLimbLab).GetField(field, Scope).SetValue(lab, value);
                if (alternate)
                {
                    typeof(LowerLimbLab).GetMethod("SelectHuman", Scope).Invoke(lab, new object[] { 1, false });
                    yield return null;
                }
                typeof(LowerLimbLab).GetMethod("Switch", Scope).Invoke(lab, new object[] { 2 });
                var legs = Field<Array>(lab, "legs");
                var feet = new Transform[2];
                for (int i = 0; i < 2; i++) feet[i] = Field<Transform>(legs.GetValue(i), "ankle");
                var previous = new[] { feet[0].position, feet[1].position };
                float travel = 0, phase = 0, peakDrift = 0, peakFloor = 0, peakError = 0, pauseMotion = 0;
                int samples = 0;
                var folder = Environment.GetEnvironmentVariable("NL_R3_TRACE");
                // UnityTest resumes after Update but before LateUpdate. Sample
                // both transforms after the same complete update pair.
                lab.enabled = false;
                var update = typeof(LowerLimbLab).GetMethod("Update", Scope);
                var late = typeof(LowerLimbLab).GetMethod("LateUpdate", Scope);
                Set("running", true);
                for (int k = 0; k < 210; k++)
                {
                    if (k == 74 || k == 83) Set("paused", k == 74);
                    if (alternate && k == 42) Set("stride", .45f);
                    if (alternate && k == 70) Set("stride", .9f);
                    if (k == 109) Set("running", false);
                    yield return null;
                    update.Invoke(lab, null);
                    late.Invoke(lab, null);
                    float next = Field<float>(lab, "phase"), belt = Field<float>(lab, "travel");
                    float distance = Mathf.Repeat(belt - travel + .1f, .2f) - .1f;
                    for (int i = 0; i < 2; i++)
                    {
                        var p = feet[i].position;
                        if (k >= 74 && k < 83) pauseMotion = Mathf.Max(pauseMotion, Vector3.Distance(previous[i], p));
                        float u = Mathf.Repeat(phase + i * .5f, 1f);
                        float v = Mathf.Repeat(next + i * .5f, 1f);
                        if (u < .5f && v <= .5f && v >= u && distance > .00001f)
                        {
                            peakDrift = Mathf.Max(peakDrift, Mathf.Abs(p.z - previous[i].z + distance));
                            peakFloor = Mathf.Max(peakFloor, Mathf.Abs(Field<float>(legs.GetValue(i), "floor")));
                            samples++;
                        }
                        peakError = Mathf.Max(peakError, Field<float>(legs.GetValue(i), "error"));
                        previous[i] = p;
                    }
                    phase = next;
                    travel = belt;
                    if (k == 78 && !string.IsNullOrEmpty(folder)) Capture(Camera.main, Path.Combine(folder, alternate ? "stance-alt.png" : "stance.png"));
                }
                Debug.Log($"LL01 samples={samples} driftMm={1000*peakDrift:F5} floorMm={1000*peakFloor:F4} ikMm={1000*peakError:F4} pauseMm={1000*pauseMotion:F5}");
                Assert.Greater(samples, 75);
                Assert.AreEqual(0f, Field<float>(lab, "blend"));
                Assert.Less(pauseMotion, .00001f);
                for (int i = 0; i < 2; i++)
                    Assert.Less(Vector3.Distance(feet[i].position, Field<Vector3>(legs.GetValue(i), "restAnkle")), .001f);
                Assert.Less(peakFloor, .001f);
                Assert.Less(peakError, .001f);
                Assert.Less(peakDrift, .001f);
            }
            finally { Time.captureFramerate = oldRate; }
        }

        static void Capture(Camera camera, string path)
        {
            var target = RenderTexture.GetTemporary(960, 720, 24);
            var active = RenderTexture.active;
            var saved = camera.targetTexture;
            var image = new Texture2D(960, 720, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0,0,960,720),0,0);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = saved;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(image);
            }
        }
    }
}
