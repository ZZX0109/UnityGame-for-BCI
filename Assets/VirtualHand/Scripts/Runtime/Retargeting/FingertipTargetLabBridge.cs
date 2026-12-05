// Task-owned H05-104: interactive fingertip-target lab scene wiring.
// The lab owns both sides (left/right FingertipTargetLab instances), an
// on-screen status display (residual, refusal reasons, provenance), and a
// MonoBehaviour bridge that serves the accepted IK proposals to the
// production HandInputRouter through the authorized IHandPoseProvider
// contract. No bone Transform writes anywhere.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Runtime bridge: holds the two side labs and serves the latest IK
    /// proposals to the production Router as an IHandPoseProvider.
    /// SourceCategory is "manual" — the targets are user-dragged handles,
    /// and the lab must never claim device or measured provenance.
    /// </summary>
    public class FingertipTargetLabBridge : MonoBehaviour, IHandPoseProvider
    {
        FingertipTargetLab _left;
        FingertipTargetLab _right;

        public FingertipTargetLab Left => _left;
        public FingertipTargetLab Right => _right;

        public void Bind(FingertipTargetLab left, FingertipTargetLab right)
        {
            _left = left;
            _right = right;
        }

        public string ProviderName => "FingertipTargetLab";
        public bool IsActive => true;
        public string SourceCategory => "manual";

        public float[] GetPose(SeatedHandSide side)
        {
            var lab = side == SeatedHandSide.Left ? _left : _right;
            if (lab == null) return null;
            var result = lab.LastResult;
            if (result == null) return null; // no targets: contribute nothing
            return result.Controls;
        }

        public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition,
            out Quaternion worldRotation)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false; // the lab does not drive the wrist
        }
    }
}
