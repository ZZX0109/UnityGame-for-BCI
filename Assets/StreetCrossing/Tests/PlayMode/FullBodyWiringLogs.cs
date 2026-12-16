using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;

namespace StreetCrossing.Tests.PlayMode
{
    internal static class FullBodyWiringLogs
    {
        internal static void ExpectWiringSequence()
        {
            LogAssert.Expect(LogType.Log, "[StreetCrossingFullBodyBinding] Elena wrist landmark alignment 2/2 hands (target <2 cm residual).");
            LogAssert.Expect(LogType.Log, new Regex(@"^\[AvatarSkinQuality\] Pinned 10 SkinnedMeshRenderer\(s\) to Bone4; global default skinWeights=\w+ at quality level \d+ \('[^']+'\)\. Global settings untouched\.$"));
            foreach (var side in new[] { "L", "R" })
            {
                LogAssert.Expect(LogType.Log, new Regex(@"^\[AvatarWristCuffFit\] ElenaHand_" + side +
                    @": samples \d+/\d+, cuff [\d.]+/[\d.]+, body [\d.]+/[\d.]+$"));
                LogAssert.Expect(LogType.Log, new Regex(@"^\[AvatarWristCuffFit\] " + side +
                    @" width [\d.]+->[\d.]+m depth [\d.]+->[\d.]+m gains [\d.]+/[\d.]+; changed [1-9]\d* vertices\.$"));
            }
            LogAssert.Expect(LogType.Log, "[AvatarWristCuffFit] inspected 2 hand roots; fitted 2 meshes.");
        }
    }
}
