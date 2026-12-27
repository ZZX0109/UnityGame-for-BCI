using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    public sealed partial class BareHandContactCheck
    {
        [Tooltip("W02 pouring rehearsal only. Require a fresh local observation.json before placing the desk.")]
        public bool requireObservation;
        bool monitored, placementRequested;
        TrainingRun observation;
        RunJournal journal;
        int observedAttempt;
        double nextStart;
        Vector3 deskFront;
        Quaternion toDesk;
        public string ObservationStatus { get; private set; }
        static long UtcMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        bool ObservationRequested => requireObservation ||
            Array.IndexOf(Environment.GetCommandLineArgs(),"-nlObserveW02")>=0 || AndroidRequested("observeW02");

        void ConfigureObservation()
        {
            monitored|=ObservationRequested;
            placementRequested=monitored;
            if (monitored) resumeMode=0;
        }
        // These may be wired to a supervisor's UI. Resumption always needs a new profile.
        public void RequestObservation()
        {
            if (monitored && isActiveAndEnabled && pendingPlacement && training==null &&
                Time.realtimeSinceStartupAsDouble>=nextStart)
            {
                stableSince=-1;
                placementRequested=true;
            }
        }
        public void AbortObservation()
        {
            if (monitored) StopObservation("operator");
        }
        void OnApplicationFocus(bool focused)
        {
            if (monitored && !focused) StopObservation("focus");
        }
        void OnApplicationQuit()
        {
            if (monitored) StopObservation("exit");
        }
        void WatchObservation()
        {
            if (!monitored) return;
            if (Input.GetKeyDown(KeyCode.F6)) { AbortObservation(); return; }
            if (Input.GetKeyDown(KeyCode.F5)) RequestObservation();
            if (observation==null) return;
            if (!Source || Time.timeScale<=0 || !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                StopObservation("paused");
                return;
            }
            if (!observation.Tick(Time.realtimeSinceStartupAsDouble,UtcMs,Source.Epoch))
                StopObservation(observation.Reason);
        }
        bool OpenObservation()
        {
            if (!monitored) return true;
            double now=Time.realtimeSinceStartupAsDouble;
            if (!placementRequested || now<nextStart || observation!=null) return false;
            placementRequested=false;
            try
            {
                string folder=Path.Combine(Application.persistentDataPath,"W02");
                var spec=JsonUtility.FromJson<TrainingSpec>(TrainingSpec.ReadChecked(Path.Combine(folder,"observation.json")));
                long utc=UtcMs;
                var run=new TrainingRun(spec,Application.version+"-"+Application.buildGUID,utc,now,Source.Epoch);
                journal=new RunJournal(folder,spec,utc);
                observation=run;
                activeProfile=spec;
                resumeMode=0;
                ObservationStatus="active";
                return true;
            }
            catch(Exception e)
            {
                ObservationStatus="blocked";
                Debug.LogWarning("[W02] Check observation.json, build, clock, rest and session number. "+e.GetType().Name);
                return false;
            }
        }
        void AnchorObservation()
        {
            if (!monitored) return;
            observedAttempt=training.Attempt;
            origin=space.position; rotation=space.rotation;
            previousEpoch=Source.Epoch; originId++;
            last=-1; leftValid=rightValid=false;
            var tr=trainingTable.transform;
            deskFront=tr.TransformPoint(trainingTable.center+new Vector3(0,trainingTable.size.y*.5f,-trainingTable.size.z*.5f));
            toDesk=Quaternion.Inverse(tr.rotation);
            // Transform in the same tracking space as the 26-joint ContactFrame.
            writer.WriteLine(JsonUtility.ToJson(new Anchor {
                frame=Time.frameCount, origin=space.InverseTransformPoint(deskFront),
                axes=Quaternion.Inverse(space.rotation)*tr.rotation,
                epoch=Source.Epoch, attempt=observedAttempt, session=activeProfile.session,
                plan=activeProfile.plan, profile=activeProfile, contactSession=lab.dualArms.ContactSession
            }));
            writer.Flush();
        }
        [Serializable] sealed class Anchor
        {
            public string schema="w02-desk/1", plan, contactSession;
            public TrainingSpec profile;
            public int frame,attempt,session;
            public long epoch;
            public Vector3 origin;
            public Quaternion axes;
        }
        [Serializable] sealed class EndRow
        {
            public string schema="w02-desk-end/1", reason;
            public int session;
        }
        TrainingSpec activeProfile;
        bool CheckObservation()
        {
            if (!monitored) return true;
            if (observation==null || training==null || training.Mode!=0 || training.Attempt!=observedAttempt)
                return StopObservation("task_changed");
            if (space.position!=origin || space.rotation!=rotation || (space.lossyScale-Vector3.one).sqrMagnitude>1e-8f)
                return StopObservation("origin_changed");
            double now=Time.realtimeSinceStartupAsDouble;
            if (!Source || !Source.HandSubsystemRunning || !Source.LeftFresh || !Source.RightFresh ||
                !Timely(Source.Left,now) || !Timely(Source.Right,now))
                return StopObservation("lost");
            var arm=observation.Left?Source.Left:Source.Right;
            if (!arm.TryGetJoint(XRHandJointID.Wrist,out var wrist)) return StopObservation("lost");
            var p=toDesk*(space.TransformPoint(wrist.position)-deskFront)*1000f;
            if (!observation.Observe(now,UtcMs,Source.Epoch,Source.DynamicAt,true,p.x,p.y,p.z))
                return StopObservation(observation.Reason);
            return true;
        }
        bool StopObservation(string reason)
        {
            EndMonitoredSession(reason);
            if (training!=null) ResetPlacement();
            return false;
        }
        void EndMonitoredSession(string reason)
        {
            if (!monitored) return;
            placementRequested=false;
            if (observation==null) return;
            var run=observation;
            observation=null;
            run.End(reason);
            ObservationStatus=run.Reason;
            nextStart=Time.realtimeSinceStartupAsDouble+run.RestMs/1000d;
            try
            {
                writer.Flush();
                journal.Close(run.Reason,UtcMs,run.RestMs);
                writer.WriteLine(JsonUtility.ToJson(new EndRow {session=activeProfile.session,reason=run.Reason}));
                writer.Flush();
            }
            catch(Exception e)
            {
                ObservationStatus="log_failed";
                Debug.LogError("[W02] Incomplete observation, check the local journal. "+e.GetType().Name);
            }
            activeProfile=null;
            journal=null;
            Debug.Log("[W02] Observation ended: "+ObservationStatus);
        }
    }
}
