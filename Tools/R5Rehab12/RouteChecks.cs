using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Neuralife.Rehab;

static partial class Check
{
    // Independent all-pairs oracle. No route generation or A* heuristic shared.
    static int? ReferenceCost(RoomPlan m,int start,int end,int gap=780)
    {
        const int size=RoomPlan.Count, inf=100000000;
        var dist=new int[size,size];
        for(int i=0;i<size;i++) for(int j=0;j<size;j++)
            dist[i,j]=i==j?0:m.Doors[i,j]<gap || m.Blocked[i,j]?inf:(int)Vector2.Distance(m.Centers[i],m.Centers[j]);
        for(int k=0;k<size;k++) for(int i=0;i<size;i++) for(int j=0;j<size;j++)
            dist[i,j]=Math.Min(dist[i,j],dist[i,k]+dist[k,j]);
        return dist[start,end]==inf?null:dist[start,end];
    }

    static void RouteTests(string folder)
    {
        const int end=RoomPlan.Count-1;
        int extra=0,detours=0,worst=-1,deadEnds=0;
        using var table=new StreamWriter(Path.Combine(folder,"routes.csv"));
        table.WriteLine("seed,blocked_a,blocked_b,original_mm,replanned_mm,extra_mm,landmark_distance");
        for(int seed=0;seed<1000;seed++)
        {
            var m=new RoomPlan(seed);
            var path=m.Route(0,end);
            int distance=m.Cost(path).Value;
            Is(distance==ReferenceCost(m,0,end) && path.First()==0 && path.Last()==end,"route");
            int pos=1+seed%(path.Length-2);
            int a=path[pos],b=path[pos+1];
            int spent=m.Cost(path.Take(pos+1).ToArray()).Value;
            m.Close(a,b);
            var replacement=m.Route(a,end);
            Is(!m.Cost(path).HasValue && replacement!=null && replacement.First()==a &&
                replacement.Last()==end && m.Cost(replacement)==ReferenceCost(m,a,end),"closure");
            var replay=path.Take(pos).Concat(replacement).ToArray();
            int delta=m.Cost(replay).Value-distance;
            int edits=RoomPlan.LandmarkErrors(path,replay);
            Is(delta>=0 && edits>0 && m.Cost(replay)==spent+m.Cost(replacement),"replan");
            if(delta>0)detours++;
            extra+=delta;
            table.WriteLine($"{seed},{a},{b},{distance},{distance+delta},{delta},{edits}");
            if(delta>worst)
            {
                var doors=Enumerable.Range(0,end).SelectMany(i=>Enumerable.Range(i+1,end-i)
                    .Where(j=>m.Doors[i,j]>0).Select(j=>new[]{i,j,m.Doors[i,j]}));
                var data=new{seed,centersMm=m.Centers.Select(p=>new[]{p.X,p.Y}),doors,closed=new[]{a,b},
                    guide=path,actual=replay,extraMm=delta};
                File.WriteAllText(Path.Combine(folder,"map.json"),JsonSerializer.Serialize(data)+"\n");
                worst=delta;
            }
            m.Close(end,end-1);m.Close(end,end-RoomPlan.Columns);
            Is(m.Route(0,end)==null && ReferenceCost(m,0,end)==null,"no score");
            deadEnds++;
        }
        var door=new RoomPlan(0);
        door.Doors[0,1]=779;Is(!door.Open(0,1),"clearance");
        door.Doors[0,1]=780;Is(door.Open(0,1),"threshold");
        Is(RoomPlan.LandmarkErrors(new[]{1,2,3},new[]{1,2,1,2,3})==2 &&
            RoomPlan.LandmarkErrors(new[]{1,2},new[]{1,2})==0,"memory");
        foreach(int width in new[]{550,700,1200})
        {
            var other=new RoomPlan(56,width,70);
            Is(other.Cost(other.Route(0,end))==ReferenceCost(other,0,end,width+140),"chair width");
        }
        results["M06"]=new{maps=1000,oracleMatches=3000,detours,meanExtraM=extra/1e6,maxExtraM=worst*.001,deadEnds};
    }
}
