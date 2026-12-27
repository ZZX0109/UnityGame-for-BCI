namespace GooseCove.Sorting
{
    public enum GooseSample { Lost, Reused, Fresh }

    // Dynamic hand observations and the physics loop can run at different rates.
    // Repeated physics ticks may drive the spring but may never synthesize a new sample.
    public sealed class GooseFrameClock
    {
        long epoch = -1, sequence = -1;
        double previous = -1;
        const double Lifetime = .045;

        public void Reset(long source, long frame)
        {
            epoch = source;
            sequence = frame;
            previous = -1;
        }

        public GooseSample Accept(long source, long frame, double at, double now)
        {
            if (source < epoch || (source == epoch && frame < sequence)) return GooseSample.Lost;
            if (source != epoch || frame <= 0 ||
                !(at >= 0 && now >= at && now < at + Lifetime))
            {
                Reset(source, frame);
                return GooseSample.Lost;
            }
            if (frame == sequence)
                return at == previous ? GooseSample.Reused : GooseSample.Lost;
            sequence = frame;
            if (previous >= 0 && (at <= previous || at >= previous + Lifetime))
            {
                previous = -1;
                return GooseSample.Lost;
            }
            previous = at;
            return GooseSample.Fresh;
        }
    }
}
