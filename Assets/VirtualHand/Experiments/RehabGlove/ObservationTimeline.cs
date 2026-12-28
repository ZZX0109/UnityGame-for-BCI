using System;
using System.Globalization;
using System.IO;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum SignalType { Intent, Emg, Permission, Acknowledgement, Movement, Display, Cancel }
    public enum RequestState { Idle, Waiting, Acknowledged, Cancelled, Expired, Observed }

    // One outstanding virtual request, monotonic IDs. Never sends a command.
    public sealed class ObservationTimeline
    {
        readonly TextWriter output;
        long lastId = -1;
        double deadline, local = -1;
        public RequestState State { get; private set; }
        readonly string keys;
        public ObservationTimeline(TextWriter output,string sessionId="synthetic",int trialId=0)
        {
            if(string.IsNullOrWhiteSpace(sessionId)||sessionId.IndexOfAny(new[]{',','\n','\r'})>=0||trialId<0)throw new ArgumentException();
            keys=","+sessionId+","+trialId;
            this.output = output;
            output.WriteLine("id,event,device_seconds,arrival_seconds,offset_seconds,age_seconds,value,origin,status,sessionId,trial");
        }
        public void Tick(double now)
        {
            if (!double.IsFinite(now) || now < local) throw new ArgumentException(nameof(now));
            local = now;
            if ((State == RequestState.Waiting || State == RequestState.Acknowledged) && now >= deadline)
            {
                State = RequestState.Expired;
                output.WriteLine(FormattableString.Invariant($"{lastId},expiry,,{now:R},,,,software,Expired{keys}"));
            }
        }
        public bool Receive(long id, SignalType type, double source, double now, float value, GloveProvenance origin,
            double? offset = null)
        {
            Tick(now);
            if ((uint)type > (uint)SignalType.Cancel || (uint)origin > (uint)GloveProvenance.Preset || id < 0 ||
                !double.IsFinite(source) || !float.IsFinite(value) || value < 0 || value > 1 ||
                offset.HasValue && !double.IsFinite(offset.Value)) return false;
            double? age = offset.HasValue ? now - (source + offset.Value) : null;
            bool active = State == RequestState.Waiting || State == RequestState.Acknowledged;
            bool accepted = true;
            switch (type)
            {
                case SignalType.Permission:
                    accepted = !active && value == 1 && id > lastId && age.HasValue && age >= 0 && age < .5;
                    if (accepted) { lastId = id; deadline = now + 1; State = RequestState.Waiting; }
                    break;
                case SignalType.Cancel:
                    accepted = active && id == lastId;
                    if (accepted) State = RequestState.Cancelled;
                    break;
                case SignalType.Acknowledgement:
                    accepted = id == lastId && State == RequestState.Waiting && value == 1 &&
                        (!age.HasValue || age >= 0 && source + offset >= deadline - 1);
                    if (accepted) State = RequestState.Acknowledged;
                    break;
                case SignalType.Movement:
                    accepted = active && id == lastId && value > 0 && origin == GloveProvenance.Measured &&
                        age.HasValue && age >= 0 && now - age >= deadline - 1;
                    if (accepted) State = RequestState.Observed;
                    break;
            }
            output.WriteLine(FormattableString.Invariant($"{id},{type},{source:R},{now:R},{offset:R},{age:R},{value:R},{origin},{(accepted ? State.ToString() : "rejected")}{keys}"));
            return accepted;
        }
    }
}
