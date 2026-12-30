namespace Neuralife.Integration
{
    // One owner per side. A rejection is a barrier even if focus returns
    // before the next Dynamic callback. A late render has no consumption API.
    public sealed class H39Clock
    {
        public bool Visible{get;private set;}
        public int Consumed{get;private set;}
        long session=-1,sequence=-1;
        public void Barrier(long epoch,long seq)
        {
            if(epoch<session)return;
            sequence=session==epoch?System.Math.Max(seq,sequence):seq;
            session=epoch;Visible=false;
        }
        public bool Read(long epoch,long seq,bool current)
        {
            if(epoch<session||epoch==session&&seq<sequence)return false;
            if(!current||seq<1){Barrier(epoch,seq);return false;}
            if(session==epoch&&seq==sequence)return false;
            session=epoch;sequence=seq;Consumed++;Visible=true;return true;
        }
    }
}
