#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests.R19
{
    public sealed class ExchangeReplayChecks
    {
        // These clips contain only recorded synthetic operator commands.
        // The 406 failure stopped immediately at the first unbound step.
        // It cannot prove the subsequent three-step transfer by itself.
        [UnityTest,Explicit("Local synthetic input from Tools/Integration/prepare_exchange.py")]
        public IEnumerator BoxContactThroughLastInput() =>
            Replay(406,SeatedHandSide.Left,539);

        [UnityTest,Explicit("Local synthetic input from Tools/Integration/prepare_exchange.py")]
        public IEnumerator CylinderRestAtLastInput() =>
            Replay(407,SeatedHandSide.Right,1724);

        static IEnumerator Replay(int id,SeatedHandSide giver,int count)
        {
            string dir=Environment.GetEnvironmentVariable("NEURALIFE_EXCHANGE_REPLAY");
            Assert.IsNotEmpty(dir);
            string path=Path.Combine(dir,$"exchange-{id}-{giver}.ndjson");
            using(var sha=SHA256.Create())
            using(var file=File.OpenRead(path))
                Assert.AreEqual(id==406
                    ? "7e5521c14f794f0273c45db9d4db11c6373e531738523498f6598a423ef862c6"
                    : "7c9836518564d3a792d5ce979243f23690f84040d0913f8c855fcc19c681006b",
                    BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant());
            Assert.AreEqual(count,File.ReadLines(path).Count());
            yield return EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var desk=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.True(desk.StartTransferDesk(id-404,giver));
            yield return new WaitForSeconds(1.1f);
            var rec=desk.GetComponent<HoiRecorder>();
            var receiver=giver==SeatedHandSide.Left?FingerContactHand.Right:FingerContactHand.Left;
            var prop=desk.ManualTargets.Single(item=>item.objectId==id).GetComponent<Rigidbody>();
            int lifted=0, acquired=0, lost=0;
            ManualGraspFeedback last=default;
            rec.Replay(path);
            var wait=new WaitForFixedUpdate();
            try
            {
                // The arm's FixedUpdate runs before the desktop recorder submits.
                // Prime the first command, then sample after each actual arm tick.
                // Close the stream before EOF can synthesize a release request.
                yield return wait;
                Assert.True(rec.Replaying,rec.ReplayEndReason);
                int start=desk.ManualStep;
                for(int i=0;i<count;i++)
                {
                    if(i==count-1)
                    {
                        Debug.Log($"[LastSubmit] {id} state={last.State} owner={last.Owner} transfers={desk.TransferCount}");
                        rec.End();
                    }
                    yield return wait;
                    if(i<count-1)Assert.True(rec.Replaying,rec.ReplayEndReason);
                    Assert.AreEqual(start+i+1,desk.ManualStep,"No skipped observation step");
                    Assert.True(desk.TryGetManualGraspFeedback(id,out var fb));
                    Assert.LessOrEqual(desk.executor.ActiveBindingCount,1);
                    int step=56+i;
                    if(fb.State==ManualGraspState.Lifted && fb.Owner.HasValue && fb.Owner!=receiver)lifted++;
                    if(fb.Owner==receiver)acquired++;
                    if(lifted>0 && acquired==0 && !fb.Owner.HasValue)lost++;
                    if(last.State!=fb.State || last.Owner!=fb.Owner || i==count-1)
                        Debug.Log($"[RecordedDesk] {id} input={step} state={fb.State} owner={fb.Owner} transfers={desk.TransferCount} pos={prop.position:F6} speed={prop.velocity.magnitude:F6} spin={prop.angularVelocity.magnitude:F6}");
                    last=fb;
                }
                Assert.True(prop.useGravity && !prop.isKinematic);
                Assert.Positive(lifted);
                Assert.Zero(lost,"Binding continuity lost before the receiving hand");
                if(id==406)
                {
                    Assert.AreEqual(1,desk.executor.ActiveBindingCount);
                    Assert.AreEqual(receiver,last.Owner,"Receiver at the original failure step");
                }
                else
                {
                    Assert.Positive(acquired);
                    Assert.AreEqual(1,desk.TransferCount);
                    Assert.AreEqual(0,desk.executor.ActiveBindingCount);
                    Assert.AreEqual(ManualGraspState.Placed,last.State);
                }
            }
            finally { rec.End(); }
        }
    }
}
#endif
