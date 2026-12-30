using UnityEngine;
using System.Text;

namespace Neuralife.Integration
{
    // Independent synthetic EX03 input. None of the output state is recorded as a command.
    public static class BWearSample
    {
        public static byte[] Capture(bool earlyOpen=false,int sampleMs=25)
        {
            if(sampleMs!=10&&sampleMs!=20&&sampleMs!=25&&sampleMs!=50)
                throw new System.ArgumentOutOfRangeException(nameof(sampleMs));
            var doc=new DualPanel.Snapshot{session=earlyOpen?"B.synthetic.early":"B.synthetic.carry",
                revision="B.synthetic/1",source="synthetic",sealedPath=true,size=1,strap=.58f};
            float Ramp(int t,int a,int b)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
            for(int t=0;t<=5500;t+=sampleMs)
            {
                float reach=1-Ramp(t,0,600),back=Ramp(t,4750,5400);
                float x=-.07f*reach+.096f*Ramp(t,2150,2800)+.064f*back;
                float y=.05f*reach+.065f*(Ramp(t,1400,1900)-Ramp(t,3100,3650))+.06f*back;
                int release=earlyOpen?2000:4100;
                float curl=.79f*(Ramp(t,600,925)-Ramp(t,release,release+300));
                var q=new float[20];
                for(int j=0;j<20;j+=4)
                {
                    q[j]=curl;q[j+1]=.8f*curl;q[j+2]=.76f*curl;
                    q[j+3]=j==0?.5f-.15f*curl:.5f;
                }
                doc.recorded.Add(new DualPanel.InputRow{seq=t/sampleMs,ms=t,side=0,
                    wrist=new[]{x,y,.03f*reach+.02f*back},controls=q,
                    command=t<=600||t>=release?"OPEN":"CLOSE"});
            }
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(doc));
        }
    }
}
