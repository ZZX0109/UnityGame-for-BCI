using System;
using System.Collections.Generic;
using System.Numerics;

namespace Neuralife.Rehab
{
    // Axis-aligned rooms, central doorways and unoccupied turning areas.
    // All dimensions in mm. A blocked door is impassable in both directions.
    public sealed class RoomPlan
    {
        public const int Columns=6,Rows=5,Count=Columns*Rows;
        public readonly Vector2[] Centers=new Vector2[Count];
        public readonly int[,] Doors=new int[Count,Count];
        public readonly bool[,] Blocked=new bool[Count,Count];
        public readonly int Minimum;
        public RoomPlan(int seed,int chairWidth=680,int sideMargin=50)
        {
            if(chairWidth<=0 || chairWidth>1500 || sideMargin<0 || sideMargin>500)
                throw new ArgumentOutOfRangeException(nameof(chairWidth));
            Minimum=chairWidth+2*sideMargin;
            var rng=new Random(seed);
            var x=new int[Columns];var y=new int[Rows];
            for(int i=1;i<x.Length;i++)x[i]=x[i-1]+rng.Next(25,47)*100;
            for(int j=1;j<y.Length;j++)y[j]=y[j-1]+rng.Next(25,47)*100;
            void Door(int a,int b,bool outside)
            {
                // The perimeter offers two independent routes for the default width.
                int gap=outside?rng.Next(82,111)*10:rng.Next(6)==0?0:rng.Next(62,111)*10;
                Doors[a,b]=Doors[b,a]=gap;
            }
            for(int j=0;j<Rows;j++)for(int i=0;i<Columns;i++)
            {
                int a=i+j*Columns;
                Centers[a]=new Vector2(x[i],y[j]);
                if(i>0)Door(a,a-1,j==0 || j==Rows-1);
                if(j>0)Door(a,a-Columns,i==0 || i==Columns-1);
            }
        }
        public void Close(int a,int b) { Blocked[a,b]=Blocked[b,a]=true; }
        int Distance(int a,int b)
        {
            var delta=Centers[a]-Centers[b];
            return (int)(Math.Abs(delta.X)+Math.Abs(delta.Y));
        }
        public bool Open(int a,int b)=>!Blocked[a,b] && Doors[a,b]>=Minimum;
        public int? Cost(IReadOnlyList<int> route)
        {
            if(route==null || route.Count==0)return null;
            int d=0;
            for(int i=0;i<route.Count;i++)
            {
                int b=route[i];
                if(b<0 || b>=Count)return null;
                if(i==0)continue;
                int a=route[i-1];
                if(!Open(a,b))return null;
                int leg=Distance(a,b);
                if(d>int.MaxValue-leg)return null;
                d+=leg;
            }
            return d;
        }
        // Manhattan is consistent because each edge is axis aligned.
        public int[] Route(int start,int target)
        {
            if(start<0 || start>=Count || target<0 || target>=Count)return null;
            var g=new int[Count];var prev=new int[Count];var visited=new bool[Count];
            Array.Fill(g,int.MaxValue); g[start]=0;
            while(true)
            {
                int a=-1,best=int.MaxValue;
                for(int i=0;i<Count;i++)
                    if(!visited[i] && g[i]!=int.MaxValue && g[i]+Distance(i,target)<best)
                    {a=i;best=g[i]+Distance(i,target);}
                if(a<0)return null;
                if(a==target)
                {
                    var plan=new List<int>{target};
                    while(a!=start)plan.Add(a=prev[a]);
                    plan.Reverse();return plan.ToArray();
                }
                visited[a]=true;
                for(int b=0;b<Count;b++)
                {
                    if(!Open(a,b) || visited[b])continue;
                    int candidate=g[a]+Distance(a,b);
                    if(candidate<g[b]) {g[b]=candidate;prev[b]=a;}
                }
            }
        }
        // Edit distance compares remembered landmarks, separately from travel length.
        public static int LandmarkErrors(int[] guide,int[] recall)
        {
            if(guide==null || recall==null)throw new ArgumentNullException();
            var row=new int[guide.Length+1];
            for(int j=0;j<row.Length;j++)row[j]=j;
            for(int i=1;i<=recall.Length;i++)
            {
                int prior=row[0];row[0]=i;
                for(int j=1;j<row.Length;j++)
                {
                    int d=Math.Min(1+Math.Min(row[j-1],row[j]),prior+(guide[j-1]==recall[i-1]?0:1));
                    prior=row[j];row[j]=d;
                }
            }
            return row[guide.Length];
        }
    }
}
