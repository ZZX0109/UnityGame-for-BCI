using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.Integration
{
    // The driver publishes the current physics step. Copy at most one final
    // contact per digit. No query, replay injection or changes to the event list.
    public sealed class Arm7Touch
    {
        readonly FingerContactEvent[] points=new FingerContactEvent[10];
        int mask;
        public int Count{get;private set;}
        public void Reset(){mask=Count=0;}
        public void Read(IReadOnlyList<FingerContactEvent> events)
        {
            Reset();
            if(events==null)return;
            for(int i=0;i<events.Count;i++)
            {
                var e=events[i];
                if((uint)e.Hand>=2||(uint)e.Finger>=5)continue;
                int index=(int)e.Hand*5+(int)e.Finger;
                int bit=1<<index;
                if(e.Type==FingerContactEventType.Up||e.Type==FingerContactEventType.Cancel)
                {
                    if((mask&bit)!=0&&points[index].ObjectId==e.ObjectId){mask&=~bit;Count--;}
                    continue;
                }
                if((uint)e.Type>2||!(e.Point.sqrMagnitude<float.PositiveInfinity))continue;
                if((mask&bit)==0)Count++;
                points[index]=e;mask|=bit;
            }
        }
        public bool TryRead(int index,out FingerContactEvent e)
        {
            if((uint)index>=10||(mask&(1<<index))==0){e=default;return false;}
            e=points[index];return true;
        }
    }
}
