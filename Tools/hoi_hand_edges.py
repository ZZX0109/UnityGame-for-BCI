"""Independent hand-to-hand edge tests at recorder captures. Counts are rays, not contact points."""
import csv
from pathlib import Path
import sys
from hoi_reference import mesh, o, np


def edges(a,b):
    v,f=mesh(a)
    x,y=mesh(b)
    scene=o.t.geometry.RaycastingScene()
    scene.add_triangles(o.core.Tensor(x),o.core.Tensor(y))
    tri=v[f]
    rays=np.concatenate([tri,np.roll(tri,-1,axis=1)-tri],axis=-1).reshape(-1,6)
    hits=scene.cast_rays(o.core.Tensor(rays))["t_hit"].numpy()
    return int(np.count_nonzero((hits>=0)&(hits<=1)))


def main():
    with Path('evidence/HOI/opposite-hand.csv').open("w",newline="",encoding="utf8") as out:
        writer=csv.writer(out)
        writer.writerow(["session","step","frame","event","left_to_right_edges","right_to_left_edges"])
        for folder in map(Path,sys.argv[1:]):
            for left in sorted((folder/'captures').glob('*-Left.obj')):
                stem=left.stem.removesuffix('-Left')
                right=left.with_name(stem+'-Right.obj')
                writer.writerow([folder.name,*stem.split('-',3)[:2],stem.split('-',3)[3],edges(left,right),edges(right,left)])


if __name__=='__main__':
    main()
