using System;
using Neuralife.Rehab;
namespace Neuralife.R6
{
    public sealed class VirtualGrip
    {
        public readonly TerminalHand Hand = new TerminalHand();
        public bool Stopped { get; private set; }
        private int last = -1;
        public bool Apply(int ms, double closure, bool valid)
        {
            if (Stopped || !valid || ms <= last || !(closure >= 0 && closure <= 1) || (last >= 0 && ms-last>100))
            {
                Stopped = true;
                return false;
            }
            last = ms;
            Hand.Map(1 - closure);
            return true;
        }
    }
}
