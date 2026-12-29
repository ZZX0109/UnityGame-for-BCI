using Neuralife.XR;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Neuralife.Wheelchair
{
    public sealed partial class WheelchairIndoor : IE50ReachReader
    {
        E50Workspace workspace;
        E50ReachOverlay reachPanel;
        ReachAdvice advice;
        bool reachPractice,previewBatch,wasLocked,wasBatch;
        double untilRefresh;
        internal int ReachChecks {get;private set;}
        public bool ReachPractice => reachPractice;
        bool OnDuty => profile.IsE50 && replayState==null && !PicoXR.Requested && !External && !switchingVehicle;
        bool ParkReady => Task.Docked && Task.TableClear && Task.InputValid && !drive.Authorized &&
            !interruptionPending && !paused && !unfocused && !confirm && !park;
        public ReachAdvice ReachAdvice
        {
            get
            {
                if(!reachPractice || !OnDuty)return default;
                if(!ParkReady || !Fresh || AtTable!=wasLocked)
                    return new ReachAdvice(ReachState.NotParked,previewBatch,AtTable);
                return advice;
            }
        }

        // Optional practice mode, off on every scene load. No control or
        // confirmation path consults this state. Playback always uses original input.
        public void SetReachPractice(bool enabled,bool batch=true)
        {
            reachPractice=enabled && OnDuty;
            previewBatch=batch;
            advice=default;
            untilRefresh=0;
            if(reachPractice)
            {
                workspace??=new E50Workspace(this,view);
                RefreshPractice(0);
            }
        }
        void DrawPractice()
        {
            if(!reachPractice || !OnDuty || TopView || Perspective!=ViewMode.Driver)
            {
                reachPanel?.Hide();return;
            }
            reachPanel??=new E50ReachOverlay(this,view);
            reachPanel.Show(workspace,ReachAdvice);
        }
        void PracticeKeys(Keyboard k)
        {
            if(!OnDuty)return;
            if(k.f7Key.wasPressedThisFrame)SetReachPractice(!reachPractice,true);
            if(k.f8Key.wasPressedThisFrame && !AtTable)SetReachPractice(true,reachPractice && !previewBatch);
        }
        void RefreshPractice(float dt)
        {
            if(!reachPractice)return;
            if(!OnDuty || !ParkReady || !Fresh)
            {
                advice=new ReachAdvice(ReachState.NotParked,previewBatch,AtTable);
                untilRefresh=0;
                return;
            }
            bool three=AtTable?Cup.Multi:previewBatch;
            untilRefresh-=dt;
            if(untilRefresh>1e-5 && wasLocked==AtTable && wasBatch==three)return;
            wasLocked=AtTable;wasBatch=three;untilRefresh=.2;
            ++ReachChecks;
            advice=workspace.Evaluate(Axle.position,Axle.rotation,three,AtTable,
                !AtTable && !driver.Holding && !coasting && !TopView && Perspective==ViewMode.Driver);
        }
    }
}
