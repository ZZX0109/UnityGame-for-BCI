using System;
using UnityEngine;

namespace Neuralife.Integration
{
    public sealed partial class H39Mount
    {
        [Flags] public enum Zone { Shoulder=1,UpperArm=2,Elbow=4,Forearm=8,Wrist=16,Digits=32,All=63 }
        public Zone VisibleZones=Zone.All;
        public static Zone Region(string key)
        {
            if(!key.StartsWith("A39 ",StringComparison.Ordinal))return Zone.Digits;
            string name=key.Substring(4);
            bool Is(string p)=>name.StartsWith(p,StringComparison.Ordinal);
            if(Is("upper")||Is("humerus"))return Zone.UpperArm;
            if(Is("elbow")||Is("medial")||Is("flexion")||Is("anatom"))return Zone.Elbow;
            if(Is("forearm")||Is("rail")||Is("moving")||Is("cable guide")||Is("carriage")||
               Is("pronation")||Is("rotation")||Is("support"))return Zone.Forearm;
            if(Is("wrist")||Is("single")||Is("palm")||Is("deviation")||Is("cable"))return Zone.Wrist;
            return Zone.Shoulder;
        }

        // Closed ellipsoidal plates. The ventilation slot passes through both skins.
        // Scale and position relative to the shoulder cup, never the headset.
        Mesh VentedPlate()
        {
            if(sections.TryGetValue("vent",out var mesh))return mesh;
            const int cols=10,rows=9;
            var v=new Vector3[2*(cols+1)*(rows+1)];
            var f=new System.Collections.Generic.List<int>();
            int At(int i,int j,int k)=>i+(cols+1)*(j+(rows+1)*k);
            bool Cell(int i,int j)=>i>=0&&i<cols&&j>=0&&j<rows&&!(i>=4&&i<=5&&j>=3&&j<=6);
            void Quad(int a,int b,int c,int d){f.Add(a);f.Add(b);f.Add(c);f.Add(a);f.Add(c);f.Add(d);}
            for(int j=0;j<=rows;j++)for(int i=0;i<=cols;i++){
                float l=(float)i/cols,h=(float)j/rows;
                float t=(l-.5f)*.95f*(1-.15f*Mathf.Pow(2*h-1,4));
                float phi=.29f+h*1.41f+.045f*Mathf.Cos(2*Mathf.PI*l);
                var radial=new Vector3(Mathf.Cos(t)*Mathf.Sin(phi),Mathf.Sin(t)*Mathf.Sin(phi),-Mathf.Cos(phi));
                v[At(i,j,0)]=radial*1.004f;
                v[At(i,j,1)]=radial*(1.037f+.016f*Mathf.Sin(Mathf.PI*l)*Mathf.Sin(Mathf.PI*h));
            }
            for(int y=0;y<rows;y++)for(int x=0;x<cols;x++)if(Cell(x,y)){
                int a=At(x,y,0),b=a+1,c=At(x+1,y+1,0),d=c-1,k=At(0,0,1);
                Quad(a,d,c,b);Quad(a+k,b+k,c+k,d+k);
                if(!Cell(x-1,y))Quad(a,a+k,d+k,d);
                if(!Cell(x+1,y))Quad(b,c,c+k,b+k);
                if(!Cell(x,y-1))Quad(a,b,b+k,a+k);
                if(!Cell(x,y+1))Quad(d,d+k,c+k,c);
            }
            mesh=new Mesh{name="B · 肩部开槽护板",vertices=v,triangles=f.ToArray()};
            mesh.RecalculateNormals();mesh.RecalculateBounds();sections.Add("vent",mesh);return mesh;
        }

        void Armor(Vector3 s,Quaternion upper,Vector3 shoulder,Vector3 hinge,Vector3 axis,
                   Vector3 channel,Vector3 slider,Vector3 end,Vector3 along,Vector3 neutral,Vector3 w)
        {
            if(Level>1)return;
            Vector3 point=hinge+axis*.030f;
            var lead=(slider-channel).normalized;
            var rim=Vector3.Cross(lead,axis).normalized;
            // Two saddle guides close around the moving rail, with separate travel witness marks.
            for(int i=-1;i<=1;i+=2){
                var p=Vector3.Lerp(channel,slider,.52f)+rim*(i*.012f);
                Box("A39 rail channel"+i,p-lead*.046f,p+lead*.046f,.004f,.006f,axis,steel);
                var at=Vector3.Lerp(slider,end,.49f)+rim*(i*.006f);
                Rod("A39 rail conduit"+i,slider+rim*(i*.006f),at,.0025f,teal);
            }
            if(Level!=0)return;
            // Parametric shoulder shell with six spaced, slotted lamellae and separate backing.
            for(int i=0;i<6;i++){
                var orient=upper*Quaternion.AngleAxis(60*i,Vector3.forward);
                Part("A39 shoulder vent"+i,VentedPlate(),i==2||i==5?teal:shell,s,orient,new Vector3(.097f,.097f,.084f));
                var radial=orient*new Vector3(.996f,0,-.09f);
                Rod("A39 shoulder rivet"+i,s+radial*.095f,s+radial*.102f,.007f,steel);
            }
            var cableA=shoulder+axis*.012f;
            var cableB=hinge+axis*.013f;
            var edge=Vector3.Cross((hinge-shoulder).normalized,axis).normalized;
            for(int i=-1;i<=1;i+=2)
            {
                var d=edge*i*.011f;
                Rod("A39 upper cable"+i,cableA+d,cableB+d,.0032f,teal);
                var at=Vector3.Lerp(cableA,cableB,i<0?.28f:.76f);
                Box("A39 upper keeper"+i,at-edge*.017f,at+edge*.017f,.009f,.008f,axis,ink);
                Rod("A39 upper fastener"+i,at,at+axis*.006f,.005f,steel);
            }
            for(int i=0;i<8;i++){
                var spoke=Quaternion.AngleAxis(i*45f,axis)*rim;
                var c=point+spoke*.014f;
                Rod("A39 elbow lock"+i,c-axis*.002f,c+axis*.0015f,.0036f,i==0?amber:steel);
            }
            for(int i=0;i<7;i++){
                var c=Vector3.Lerp(channel,slider,.16f+i*.095f)+axis*.0072f;
                Box("A39 rail graduation"+i,c-rim*.009f,c-rim*(i%3==0?.001f:.005f),.0012f,.0007f,axis,amber);
            }
            for(int i=-3;i<=3;i++){
                var radial=Quaternion.AngleAxis(i*15f,along)*neutral;
                var c=w-along*.077f+radial*.0488f;
                Box("A39 rotation graduation"+i,c-along*.007f,c+along*.005f,.0016f,.0012f,radial,i==0?amber:ink);
            }
        }
    }
}
