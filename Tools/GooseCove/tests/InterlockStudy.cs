// G21 offline only. A fictional two-piece sliding puzzle, never a physical lock.
using GooseCove.Workshop;

sealed class InterlockStudy
{
    readonly int[] path;
    readonly ToolAxis axis;
    readonly bool cooperative;
    int stage;
    ToolMotion rail;

    public InterlockStudy(ToolAxis axis, bool mirrored, bool cooperative)
    {
        this.axis=axis;
        this.cooperative=cooperative;
        path=mirrored ? new[]{1,0,0,1} : new[]{0,1,1,0};
    }

    public bool Assembled => stage==4;
    public string Move(int piece,int hand,int anchor,Point delta)
    {
        if (Assembled) return "finished";
        if (hand<0 || hand>1 || cooperative && anchor!=1-hand) return "anchor";
        if (piece!=path[stage]) return "interlocked";
        if (rail==null)
            rail=new ToolMotion(Bench.Drawer,new ToolSetup { axis=axis, direction=stage<2?1:-1,
                travel=.03f, radius=.02f });
        Point along=rail.Setup.Axis;
        if ((delta-along*delta.Dot(along)).Length>.001f) return "off_axis";
        var result=rail.Step(delta,0,false,true,false);
        if (result!="target") return result;
        stage++;
        rail=null;
        return Assembled ? "assembled" : stage==2 ? "apart" : "moved";
    }
}
