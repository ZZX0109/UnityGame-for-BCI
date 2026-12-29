using System;
using System.Numerics;
using System.Linq;
using System.Collections.Generic;
using Neuralife.Mobility;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class Navigation : Lab
    {
        public override string Id=>"M06";
        public override string Title=>"虚拟轮椅路线记忆";
        public override string Controls=>"guide=示范|recall=复行|detour=绕行|north=向上|south=向下|east=向右|west=向左|pick=取杯|wrong=取书|hint=提示|pause=暂停|resume=继续|resetpos=重定位|orbit=Orbit|e50=E50 预览";
        public override string Demo=>"guide north east east pick west west south";
        public override string Fault=>"detour north east";
        // The edges model straight crossings. Nodes assume a clear 1.5 m turning pad.
        public readonly Vector2[] P;
        readonly (int a,int b,float width)[] edges={
            (0,1,.94f),(1,2,.86f),(2,3,.92f),(0,4,.85f),(4,5,.9f),
            (5,6,.98f),(6,3,.9f),(2,5,.64f),(1,7,.84f)};
        public readonly List<int> Trail=new List<int>{0};
        public int Node,Collisions,WrongTurns,Repeats,Hints,ActiveMs,WrongItems,Pauses;
        public bool Carry,Paused,Closed;
        public double Travel,Shortest;
        public enum Passage { Open, Contact, Margin, Closed }
        public bool E50 {get;private set;}
        public float Width=ChairFootprint.OrbitWidth;
        public const float SideMargin=.05f;
        int last;
        public Navigation(int seed=0)
        {
            float y=2+(seed%7)*.06f;
            P=new[]{new Vector2(0,0),new Vector2(0,y),new Vector2(2,y),new Vector2(4,y),
                new Vector2(0,-2),new Vector2(2,-2),new Vector2(4,-2),new Vector2(-2,y)};
            Configure("guide");
        }
        public Passage CheckOpening(float opening)
        {
            float gap=ChairFootprint.SideGap(opening,Width);
            if(!(Width>0) || !Finite(gap) || gap<=0) return Passage.Contact;
            return gap+1e-6f<SideMargin?Passage.Margin:Passage.Open;
        }
        Passage Access((int a,int b,float width) e)
            => Closed && e.a==1 && e.b==2 ? Passage.Closed : CheckOpening(e.width);
        bool Open((int a,int b,float width) e)=>Access(e)==Passage.Open;
        IEnumerable<int> Neighbors(int node)=>edges.Where(e=>Open(e) && (e.a==node || e.b==node)).Select(e=>e.a==node?e.b:e.a);
        public double Distance(int from,int to)
        {
            var cost=P.Select(_=>double.PositiveInfinity).ToArray();cost[from]=0;
            var left=new HashSet<int>(Enumerable.Range(0,P.Length));
            while(left.Count>0)
            {
                int a=left.OrderBy(i=>cost[i]).First();left.Remove(a);
                if(a==to || double.IsInfinity(cost[a])) break;
                foreach(var b in Neighbors(a)) cost[b]=Math.Min(cost[b],cost[a]+Vector2.Distance(P[a],P[b]));
            }
            return cost[to];
        }
        public void Configure(string mode)
        {
            if(Locked || Done)return;
            Condition=mode;Closed=mode=="detour"; Target=mode=="recall"?null:"shelf";
            Metrics["e50Preview"]=E50?1:0;
            Metrics["widthM"]=Finite(Width)?Width:(double?)null;
            Metrics["sideMarginM"]=SideMargin;
            Shortest=2*Distance(0,3);
            if(!Finite(Shortest) || P.Distinct().Count()!=P.Length)
            {Metrics["pathRatio"]=null;Halt("invalid_map");return;}
            Metrics["shortestM"]=Shortest;State="outbound";
        }
        int Best()=>Neighbors(Node).OrderBy(i=>Vector2.Distance(P[Node],P[i])+Distance(i,Carry?0:3)).First();
        public void Move(int dest)
        {
            if(Locked || Done || Paused)return;
            var edge=edges.FirstOrDefault(e=>(e.a==Node && e.b==dest)||(e.b==Node && e.a==dest));
            if(edge.width==0 || Access(edge)==Passage.Closed)
            {Metrics["collisions"]=++Collisions;Reject("blocked");return;}
            Metrics["edgeSideGapM"]=ChairFootprint.SideGap(edge.width,Width);
            if(Access(edge)==Passage.Contact)
            {Metrics["collisions"]=++Collisions;Reject("geometry_contact");return;}
            if(Access(edge)==Passage.Margin)
            {Reject("clearance_policy");return;}
            if(Distance(dest,Carry?0:3)>Distance(Node,Carry?0:3)) WrongTurns++;
            if(Trail.Contains(dest)) Repeats++;
            Travel+=Vector2.Distance(P[Node],P[dest]);Trail.Add(Node=dest);
            Metrics["distanceM"]=Travel;Metrics["node"]=Node;Metrics["wrongTurns"]=WrongTurns;
            Metrics["revisits"]=Repeats; Event="visit";
            if(Node==0 && Carry) {Metrics["pathRatio"]=Travel/Shortest;Finish("returned_with_cup");}
        }
        protected override void Act(string key)
        {
            if(!Paused && last>0) ActiveMs+=Time-last;
            Metrics["activeMs"]=ActiveMs; last=Time;
            if(key=="pause") {Paused=true;Metrics["pauses"]=++Pauses;Event="pause";return;}
            if(key=="resume") {Paused=false; Event="resume";return;}
            if(Paused)return;
            if(key=="resetpos") {Halt("teleport_invalid");return;}
            if(key=="orbit" || key=="e50")
            {
                if(Trail.Count>1) {Reject("reset_first");return;}
                E50=key=="e50";
                Width=E50?ChairFootprint.E50Width:ChairFootprint.OrbitWidth;
                Metrics.Remove("edgeSideGapM");
                Configure(Condition);
                if(!Locked) Event="vehicle_selected";
                return;
            }
            if(key=="recall" || key=="guide" || key=="detour")
            {
                if(Trail.Count>1) {Reject("reset_first");return;}
                Configure(key);return;
            }
            if(key=="hint") {Metrics["hints"]=++Hints;Event=Condition=="recall"?"hidden":"hint";return;}
            if(key=="pick" || key=="wrong")
            {
                if(Node!=3 || Carry) {Reject("out_of_range");return;}
                if(key=="wrong") {Metrics["wrongItems"]=++WrongItems;Reject("wrong_item");return;}
                Carry=true;Target="home";State="return";Event="cup_selected";return;
            }
            Vector2 dir=key=="north"?Vector2.UnitY:key=="south"?-Vector2.UnitY:key=="east"?Vector2.UnitX:-Vector2.UnitX;
            // Preserve the requested edge even if the policy rejects it.
            int n=edges.Where(e=>e.a==Node || e.b==Node).Select(e=>e.a==Node?e.b:e.a)
                .Where(i=>Vector2.Dot(Vector2.Normalize(P[i]-P[Node]),dir)>.99).DefaultIfEmpty(-1).First();
            Move(n);
        }
        public override void Draw(Canvas c)
        {
            double X(int i)=>300+P[i].X*104;
            double Y(int i)=>220-P[i].Y*72;
            foreach(var e in edges)c.Line(X(e.a),Y(e.a),X(e.b),Y(e.b),Open(e)?Ink:Access(e)==Passage.Margin?Gold:Red,12);
            for(int i=0;i<P.Length;i++)c.Dot(X(i),Y(i),17,i==0?Mint:i==3 && Condition!="recall"?Gold:Blue);
            for(int i=1;i<Trail.Count;i++) c.Line(X(Trail[i-1]),Y(Trail[i-1]),X(Trail[i]),Y(Trail[i]),Mint,4);
            if(!Done && !Locked && Condition!="recall" && (Condition=="guide" || Event=="hint") && Node!=(Carry?0:3))
                c.Line(X(Node),Y(Node),X(Best()),Y(Best()),Gold,7);
            c.Dot(X(Node),Y(Node),10,White);
            c.Label(28,18,(Condition=="recall"?"无提示    ":"起点  ·  绿     货架  ·  黄     ")+Num(Travel)+" m    "+(Paused?"暂停":""));
            c.Label(28,400,(E50?"E50 预览 · 未标定":"Orbit")+"    宽 "+Num(Width)+" m    每侧预留 "+Num(SideMargin)+" m",Blue,17);
        }
    }
}
