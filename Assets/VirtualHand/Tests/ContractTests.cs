using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>Minimal contract tests per brief: real label mapping, no train/test leak,
    /// commands-to-bones, pause/reset/hold, malformed-frame rejection. No giant matrix.</summary>
    public class ContractTests
    {
        [Test]
        public void HandMotionFrame_FrozenFields_MatchContractV1()
        {
            var f = new HandMotionFrame();
            Assert.AreEqual(1, f.version);
            Assert.AreEqual("rest", f.intent);
            Assert.AreEqual("manual", f.source);
            Assert.AreEqual(1f, f.confidence);
        }

        [TestCase("left", true, false)]
        [TestCase("right", false, true)]
        [TestCase("both", true, true)]
        [TestCase("rest", false, false)]
        public void IntentMapper_LeftRightBoth_MapToCorrectHands(string intent, bool expectLeft, bool expectRight)
        {
            Assert.AreEqual(expectLeft, IntentMapper.HandShouldGrip(intent, isLeftHand: true), "left hand");
            Assert.AreEqual(expectRight, IntentMapper.HandShouldGrip(intent, isLeftHand: false), "right hand");
        }

        [Test]
        public void PoseLibrary_AllPoses_Are20ControlsInUnitRange()
        {
            foreach (var p in new[] { PoseLibrary.Rest(), PoseLibrary.Fist(), PoseLibrary.Pinch(), PoseLibrary.Point() })
            {
                Assert.AreEqual(20, p.Length);
                Assert.IsTrue(p.All(v => v >= 0f && v <= 1f), "all controls in [0,1]");
            }
        }

        [Test]
        public void ReplayParse_MalformedLines_AreRejectedWithReason()
        {
            Assert.IsFalse(ReplayData.TryParseFrame("{\"time\":1,\"duration\":0,\"intent\":\"rest\",\"source\":\"manual\"}", out _, out string err1));
            StringAssert.Contains("duration", err1);
            Assert.IsFalse(ReplayData.TryParseFrame("{\"time\":1,\"duration\":1,\"intent\":\"spin\",\"source\":\"manual\"}", out _, out string err2));
            StringAssert.Contains("intent", err2);
            Assert.IsFalse(ReplayData.TryParseFrame("{\"time\":1,\"duration\":1,\"intent\":\"rest\",\"source\":\"manual\",\"confidence\":2.0}", out _, out string err3));
            StringAssert.Contains("confidence", err3);
            Assert.IsFalse(ReplayData.TryParseFrame("{\"time\":1,\"duration\":1,\"intent\":\"rest\",\"source\":\"manual\",\"leftJoints\":[0,0,0]}", out _, out string err4));
            StringAssert.Contains("20", err4);
            Assert.IsFalse(ReplayData.TryParseFrame("{\"time\":NaN,\"duration\":1,\"intent\":\"rest\",\"source\":\"manual\"}", out _, out string err5));
            StringAssert.Contains("time", err5);
        }

        [Test]
        public void ReplayParse_ValidGloveFrame_ParsesAllFields()
        {
            string json = "{\"version\":1,\"time\":0.5,\"duration\":0.0333,\"intent\":\"both\",\"confidence\":1.0," +
                          "\"source\":\"glove\",\"subject\":\"S1\",\"run\":\"E1/cylindrical_grip\"," +
                          "\"leftJoints\":[" + string.Join(",", Enumerable.Repeat("0.5", 20)) + "]}";
            Assert.IsTrue(ReplayData.TryParseFrame(json, out var f, out string err), err);
            Assert.AreEqual(0.5, f.time, 1e-6);
            Assert.AreEqual("S1", f.subject);
            Assert.AreEqual(20, f.leftJoints.Length);
        }

        [Test]
        public void HandRigProfile_OpenSampleIsTrueRest()
        {
            // Regression: pose20_open once returned all-0.5 while flex channels
            // have rest=0, turning the "open" sample into a half-fist.
            string path = "Assets/VirtualHand/Resources/Rig/hand_rig_profile.json";
            if (!File.Exists(path)) Assert.Ignore("profile not exported yet");
            var json = File.ReadAllText(path);
            Assert.IsTrue(HandRigProfile.TryParseText(json, out var p), "profile parses");
            Assert.AreEqual(20, p.Channels.Length, "20 channels");
            for (int i = 0; i < 20; i++)
            {
                bool isFlex = i % 4 != 3; // 4th of each block is twist/spread
                float rest = p.Channels[i].rest;
                if (isFlex)
                    Assert.AreEqual(0f, p.Open[i], 1e-4f,
                        $"open sample flex channel {i} must be 0 (rest), got {p.Open[i]}");
                Assert.AreEqual(isFlex ? 0f : 0.5f, rest, 1e-4f,
                    $"channel {i} rest offset");
            }
            // Fist sample: every finger flexion must be clearly above the open rest
            // sample. DIP calibration targets are anatomical angles divided by a
            // per-joint scale, so they are intentionally below 1.0; do not require
            // control=1.0 or the rig over-flexes.
            for (int f = 1; f < 5; f++)
                for (int j = 0; j < 3; j++)
                {
                    int idx = f * 4 + j;
                    Assert.GreaterOrEqual(p.Fist[idx], 0.25f, $"fist finger {f} joint {j} must be flexed");
                    Assert.Greater(p.Fist[idx], p.Open[idx] + 0.2f,
                                   $"fist finger {f} joint {j} must exceed open pose");
                    Assert.LessOrEqual(p.Fist[idx], 1f, $"fist finger {f} joint {j} must stay in range");
                }
        }

        [Test]
        public void ElenaNativeRigProfile_ProductionElenaMapCoversAllChannels()
        {
            var profile = Resources.Load<ElenaNativeRigProfile>("Rig/ElenaFF/ElenaNativeRig_R");
            Assert.IsNotNull(profile, "the right Elena native profile must be present in Resources");
            Assert.IsTrue(profile.TryValidate(out string reason), reason);
            Assert.AreEqual(69, profile.bones.Length, "the native profile contains the authored Elena skeleton");
            Assert.AreEqual(21, profile.bindings.Length, "one control may drive more than one bone");
        }

        [Test]
        public void ElenaNativeRigProfile_RejectsInvalidBoneAndBindingReferences()
        {
            var profile = CreateValidNativeProfileForValidation();
            try
            {
                Assert.IsTrue(profile.IsValid);
                profile.bindings[0].bonePath = "missing/bone";
                Assert.IsFalse(profile.TryValidate(out string reason));
                StringAssert.Contains("unknown bone path", reason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ElenaNativeRigProfile_RejectsCrossFingerControlBinding()
        {
            var profile = CreateValidNativeProfileForValidation();
            try
            {
                profile.bindings[4].bonePath = profile.bones
                    .Single(bone => bone.name == "middle_01").path;

                Assert.IsFalse(profile.TryValidate(out string reason));
                StringAssert.Contains("control 4", reason);
                StringAssert.Contains("middle_01", reason);
                StringAssert.Contains("expected flex channel 4", reason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ElenaNativeRigProfile_RejectsMissingThumbIndexPadLandmark()
        {
            var profile = CreateValidNativeProfileForValidation();
            try
            {
                int indexEnd = Array.FindIndex(profile.bones,
                    bone => ElenaNativeRigProfile.MatchesBone(
                        bone.name, "index_03.R_end"));
                Assert.GreaterOrEqual(indexEnd, 0);
                profile.bones[indexEnd].name = "missing_index_endpoint";

                Assert.IsFalse(profile.TryValidate(out string reason));
                StringAssert.Contains(
                    "required Elena native landmark is missing: index_03.R_end", reason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ElenaNativeRigProfile_RejectsMisclassifiedOrInterleavedThumbSpheres()
        {
            var profile = CreateValidNativeProfileForValidation();
            try
            {
                var thumbSphere = profile.fingerSpheres[0];
                thumbSphere.thumb = false;
                profile.fingerSpheres[0] = thumbSphere;
                Assert.IsFalse(profile.TryValidate(out string classificationError));
                StringAssert.Contains("thumb flag does not match", classificationError);

                thumbSphere.thumb = true;
                var indexSphere = profile.fingerSpheres[1];
                profile.fingerSpheres[0] = indexSphere;
                profile.fingerSpheres[1] = thumbSphere;
                Assert.IsFalse(profile.TryValidate(out string orderingError));
                StringAssert.Contains("must precede non-thumb spheres", orderingError);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ElenaNativeRigProfile_RejectsUnmappedControlsAndNonFiniteSamples()
        {
            var profile = CreateValidNativeProfileForValidation();
            try
            {
                profile.bindings[19].control = 16;
                profile.bindings[19].centered = false;
                profile.bindings[19].bonePath = profile.bones
                    .Single(bone => bone.name == "pinky_base").path;
                Assert.IsFalse(profile.TryValidate(out string bindingError));
                StringAssert.Contains("control 19 has no Elena bone binding", bindingError);

                profile.bindings[19].control = 19;
                profile.bindings[19].centered = true;
                profile.bindings[19].bonePath = profile.bones
                    .Single(bone => bone.name == "pinky_01").path;
                profile.openControls[0] = float.NaN;
                Assert.IsFalse(profile.TryValidate(out string sampleError));
                StringAssert.Contains("finite controls", sampleError);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        static ElenaNativeRigProfile CreateValidNativeProfileForValidation()
        {
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            profile.bones = new ElenaNativeRigProfile.NativeBone[22];
            profile.bindings = new ElenaNativeRigProfile.ControlBinding[20];
            profile.openControls = new float[20];
            profile.fistControls = Enumerable.Repeat(0.5f, 20).ToArray();
            profile.pinchControls = Enumerable.Repeat(0.25f, 20).ToArray();
            string[] fingerNames = { "index", "middle", "ring", "pinky" };
            string[] controlBoneNames =
            {
                "thumb_base", "thumb_01", "thumb_02", "thumb_03",
                "index_base", "index_01", "index_02", "index_03",
                "middle_base", "middle_01", "middle_02", "middle_03",
                "ring_base", "ring_01", "ring_02", "ring_03",
                "pinky_base", "pinky_01", "pinky_02", "pinky_03",
            };

            for (int i = 0; i < profile.bones.Length; i++)
            {
                string path = "rig/bone_" + i;
                string boneName = i < controlBoneNames.Length
                    ? controlBoneNames[i]
                    : i == 20 ? "thumb_03.R_end" : "index_03.R_end";
                profile.bones[i] = new ElenaNativeRigProfile.NativeBone
                {
                    path = path,
                    name = boneName,
                    openLocal = Quaternion.identity,
                    closedLocal = Quaternion.AngleAxis(10f, Vector3.right),
                };
            }

            profile.fingerSpheres = new[]
            {
                new ElenaNativeRigProfile.FingerSphere
                {
                    boneIndex = 2,
                    thumb = true,
                    center = Vector3.zero,
                    radius = 0.01f,
                },
                new ElenaNativeRigProfile.FingerSphere
                {
                    boneIndex = 5,
                    thumb = false,
                    center = Vector3.zero,
                    radius = 0.01f,
                },
            };

            for (int i = 0; i < 20; i++)
            {
                string boundBoneName;
                if (i < 4)
                    boundBoneName = i == 0 || i == 3 ? "thumb_base" :
                        i == 1 ? "thumb_01" : "thumb_03";
                else
                {
                    string finger = fingerNames[i / 4 - 1];
                    int slot = i % 4;
                    boundBoneName = finger + (slot == 0 || slot == 3 ? "_01" :
                        slot == 1 ? "_02" : "_03");
                }
                string boundPath = profile.bones
                    .First(bone => bone.name == boundBoneName).path;
                profile.bindings[i] = new ElenaNativeRigProfile.ControlBinding
                {
                    control = i,
                    bonePath = boundPath,
                    centered = i % 4 == 3,
                    influence = 1f,
                };
            }
            return profile;
        }

        [Test]
        public void TruthReference_IsSeparatedFromPredictions()
        {
            // Exported files: eeg_S00X_predictions.jsonl (source=prediction) and
            // eeg_S00X_truth.jsonl (source=labels) are separate files by construction.
            // This test pins the invariant that prediction frames never carry labels source.
            string dir = Path.Combine("Assets", "StreamingAssets", "Replays", "eeg");
            if (!Directory.Exists(dir)) Assert.Ignore("EEG replays not exported yet");
            var predictions = Directory.GetFiles(dir, "eeg_*_predictions.jsonl");
            Assert.IsNotEmpty(predictions, "prediction replay files must exist");
            foreach (var pred in predictions)
            {
                string truth = pred.Replace("_predictions", "_truth");
                Assert.IsTrue(File.Exists(truth), "truth file missing for " + pred);
                foreach (var line in File.ReadLines(pred))
                {
                    StringAssert.DoesNotContain("\"source\":\"labels\"", line,
                        "prediction file must not embed label source");
                    Assert.IsTrue(ReplayData.TryParseFrame(line, out var frame, out var err), err);
                    Assert.AreEqual("prediction", frame.source);
                }
            }
        }
    }
}
