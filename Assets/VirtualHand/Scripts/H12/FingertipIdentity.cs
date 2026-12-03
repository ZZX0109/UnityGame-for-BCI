using System;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-106: the immutable identity of ONE fingertip of ONE hand —
    /// the ten independent contact actors on the virtual keyboard. A
    /// fingertip is (hand side × digit kind), forms a dense 0..9 channel
    /// space (left thumb = 0 .. right pinky = 9) and maps onto the
    /// accepted <see cref="HandDigit"/> axis and the shared 8-finger
    /// <see cref="KeyboardLab.Finger"/> letter channels. Thumbs have NO
    /// letter channel: they hold the SPACE bar through their own channel.
    ///
    /// This type replaces the whole-hand-root representation: identity
    /// belongs to the TIP, never to a hand root or a fixed index-finger
    /// default. Pure value semantics — no scene references, no mutable
    /// state, safe as a dictionary key.
    /// </summary>
    public readonly struct FingertipIdentity : IEquatable<FingertipIdentity>
    {
        /// <summary>The two hands.</summary>
        public enum HandSide
        {
            Left = 0,
            Right = 1,
        }

        /// <summary>The five digits of one hand, thumb first.</summary>
        public enum Kind
        {
            Thumb = 0,
            Index = 1,
            Middle = 2,
            Ring = 3,
            Pinky = 4,
        }

        /// <summary>Total fingertip actors of both hands.</summary>
        public const int Count = 10;

        static readonly FingertipIdentity[] all =
        {
            Left(Kind.Thumb),    Left(Kind.Index),    Left(Kind.Middle),    Left(Kind.Ring),    Left(Kind.Pinky),
            Right(Kind.Thumb),   Right(Kind.Index),   Right(Kind.Middle),   Right(Kind.Ring),   Right(Kind.Pinky),
        };

        /// <summary>
        /// All ten tips in dense channel order (left thumb .. right pinky).
        /// The returned array is a defensive copy — callers cannot mutate
        /// the identity table.
        /// </summary>
        public static FingertipIdentity[] All
        {
            get { return (FingertipIdentity[])all.Clone(); }
        }

        /// <summary>Builds a fingertip identity. Throws on out-of-range parts —
        /// identity is never guessed from garbage.</summary>
        public FingertipIdentity(HandSide side, Kind kind)
        {
            if (side != HandSide.Left && side != HandSide.Right)
                throw new ArgumentOutOfRangeException(nameof(side), "hand side must be Left or Right");
            if (kind < Kind.Thumb || kind > Kind.Pinky)
                throw new ArgumentOutOfRangeException(nameof(kind), "digit kind must be Thumb..Pinky");
            Side = side;
            Finger = kind;
        }

        /// <summary>The hand the tip belongs to.</summary>
        public HandSide Side { get; }

        /// <summary>Which digit of the hand this tip is.</summary>
        public Kind Finger { get; }

        /// <summary>Dense 0..9 channel id: side*5 + digit.</summary>
        public int ChannelId { get { return (int)Side * 5 + (int)Finger; } }

        /// <summary>True for the two thumb tips (space-bar actors, no letter channel).</summary>
        public bool IsThumb { get { return Finger == Kind.Thumb; } }

        /// <summary>
        /// The shared letter channel the tip drives on the accepted
        /// buffer/arbiter axis. Thumbs have no letter channel — use
        /// <see cref="IsThumb"/> first; a thumb call throws (typed, never
        /// a silent remap).
        /// </summary>
        public KeyboardLab.Finger LetterFinger
        {
            get
            {
                if (IsThumb)
                    throw new InvalidOperationException("the thumb has no letter channel (space bar actor)");
                // KeyboardLab.Finger orders the left hand pinky-first
                // (LeftPinky=0 .. LeftIndex=3) and the right hand
                // index-first (RightIndex=4 .. RightPinky=7).
                return (KeyboardLab.Finger)(Side == HandSide.Left ? 4 - (int)Finger : (int)Finger + 3);
            }
        }

        /// <summary>The accepted ten-digit axis (LeftThumb=0 .. RightPinky=9).</summary>
        public HandDigit ToHandDigit()
        {
            return (HandDigit)ChannelId;
        }

        /// <summary>Dense-order factory.</summary>
        public static FingertipIdentity FromChannel(int channelId)
        {
            if (channelId < 0 || channelId >= Count)
                throw new ArgumentOutOfRangeException(nameof(channelId), "channel id must be 0..9");
            return All[channelId];
        }

        /// <summary>Try-parse variant that never throws.</summary>
        public static bool TryFromChannel(int channelId, out FingertipIdentity tip)
        {
            tip = default;
            if (channelId < 0 || channelId >= Count)
            {
                return false;
            }
            tip = All[channelId];
            return true;
        }

        public static FingertipIdentity Left(Kind kind) { return new FingertipIdentity(HandSide.Left, kind); }

        public static FingertipIdentity Right(Kind kind) { return new FingertipIdentity(HandSide.Right, kind); }

        public bool Equals(FingertipIdentity other)
        {
            return Side == other.Side && Finger == other.Finger;
        }

        public override bool Equals(object obj)
        {
            return obj is FingertipIdentity other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Side * 397) ^ (int)Finger;
            }
        }

        public override string ToString()
        {
            return Side + "." + Finger;
        }
    }
}
