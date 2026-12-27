"""Plot deterministic evidence from 'research' output. Requires numpy, matplotlib and Noto Sans CJK."""
import argparse
import csv
import json
from pathlib import Path
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
import numpy as np
from matplotlib.colors import LinearSegmentedColormap
from matplotlib.lines import Line2D

INK, TEAL, CORAL, BLUE, GRAY = '#142f42', '#00847a', '#d65432', '#2864a4', '#89a1b2'
plt.rcParams.update({'font.family':['Noto Sans CJK JP', 'DejaVu Sans'], 'font.size':11,
                      'axes.spines.top':False, 'axes.spines.right':False, 'axes.edgecolor':'#b2c6d3',
                      'text.color':INK, 'axes.labelcolor':INK, 'xtick.color':INK, 'ytick.color':INK,
                      'axes.titlecolor':INK, 'legend.frameon':False, 'axes.unicode_minus':False})


def plot(root, destination):
    with (root/'research.json').open() as f:
        data=json.load(f)
    def table(stem):
        return np.genfromtxt(root/(stem+'.csv'), delimiter=',', names=True)

    fig, grid = plt.subplots(3, 2, figsize=(15, 14.6))
    fig.subplots_adjust(left=.077, right=.962, top=.864, bottom=.102, wspace=.24, hspace=.66)
    fig.text(.055, .957, 'NEURALIFE     /     R5.1', color=TEAL, size=13, weight='bold')
    fig.text(.055, .913, '动作、视线与空间任务', color=INK, size=31, weight='bold')
    fig.text(.96, .922, '合成数据     /     离线计算     /     尚未真机验证', color=INK, ha='right', size=14)
    for ax in grid.flat:
        ax.grid(axis='y', color='#e6eef2', zorder=0)
        ax.set_axisbelow(True)
    def title(ax, text):
        ax.set_title(text, loc='left', fontsize=15, fontweight='bold', pad=14)
    def note(ax, text):
        ax.text(0,-.285,text,color=INK,size=10.5,transform=ax.transAxes)

    ax=grid[0,0]
    d=table('mirror')
    title(ax, 'M02    腕部横向位置与遮挡恢复')
    ok=d['eligible']>0
    ax.plot(d['ms']/1000,d['raw_mm'],color='#adbfcb',lw=.95,label='含噪输入')
    ax.plot(d['ms']/1000,d['reference_mm'],color=INK,ls='--',lw=1.5,label='参考')
    ax.plot(d['ms']/1000,np.where(ok,d['filtered_mm'],np.nan),color=TEAL,lw=2,label='平滑输出')
    ax.fill_between(d['ms']/1000,0,1,where=~ok,color='#ffe3d6',transform=ax.get_xaxis_transform())
    ax.legend(ncol=3,loc='upper center',fontsize=10);ax.set_ylim(-187,-57);ax.set_ylabel('位置  /  mm')
    ax.set_xlabel('时间  /  s')
    m=data['M02']
    note(ax,f"橙色为未计分帧。全程同帧比较的均方根误差从 {m['rawRmsMm']:.2f} 降至 {m['filteredRmsMm']:.2f} mm。")

    ax=grid[0,1]
    d=table('legs')
    title(ax,'M01    左右足跟和前掌的独立净空')
    for s,color,side in [(-1,BLUE,'左'),(1,TEAL,'右')]:
        foot=d[d['side']==s]
        for k,ls,part in [('heelY','--','跟'),('foreY','-','前掌')]:
            ax.plot(foot['ms'],1000*foot[k],ls,lw=2,color=color,label=side+part)
    ax.legend(ncol=4,loc='upper center',fontsize=10)
    ax.set_ylim(-4,130);ax.set_xlabel('时间  /  ms');ax.set_ylabel('高度  /  mm')
    note(ax,'一个坐姿周期。虚拟触地由高度和保持时间决定，未测量足底压力。')

    ax=grid[1,0]
    title(ax,'M04    可见目标遗漏热图')
    with (root/'search.csv').open() as f:
        rows=list(csv.DictReader(f))
    deg=[-12,-16,-20,-24,-28,-32,-36,-40,12,16,20,24,28,32,36,40]
    pairs=[]
    for x in deg:
        group=[r for r in rows if int(r['body_deg'])==x and int(r['visible'])]
        pairs.append((sum(r['outcome']=='miss' for r in group),len(group)))
    a=np.array(pairs).reshape(2,8,2)
    rate=a[:,:,0]/a[:,:,1]
    ax.set_facecolor('#eef2f4')
    ax.imshow(np.ma.masked_where(a[:,:,1]<10,rate),aspect='auto',cmap=LinearSegmentedColormap.from_list('miss',['#e2f4f2','#ffcc93','#ce5e4d']),
              vmin=0,vmax=.42)
    ax.grid(False)
    for i in range(2):
        for j in range(8):
            x,y=a[i,j]
            ax.text(j,i,f"{deg[8*i+j]:+d}°\n{rate[i,j]:.0%}\n{x}/{y}",ha='center',va='center',fontsize=9.4)
    ax.set_xticks([]);ax.set_yticks([0,1],['左侧','右侧'])
    ax.set_xlabel('身体中线为 0°，单元格标注角度、遗漏率和分数')
    note(ax,f"已排除 {data['M04']['excluded']} 个无效或不可见目标。灰色少于 10 次有效呈现。左右差异为预设。")

    ax=grid[1,1]
    title(ax,'M07    驻留校准的取舍')
    x=np.arange(3)
    for k,label,offset,color in [('fixedFalse','原误选',-1.5,GRAY),('calibratedFalse','校准误选',-.5,TEAL),
                                 ('fixedMiss','原漏选',.5,'#efbf9a'),('calibratedMiss','校准漏选',1.5,CORAL)]:
        ax.bar(x+.19*offset,[item[k] for item in data['M07']],width=.18,color=color,label=label)
    ax.set_xticks(x,[str(item['threshold']) for item in data['M07']]);ax.set_xlabel('各组校准后的驻留阈值  /  ms')
    ax.set_ylabel('预选次数');ax.legend(ncol=2,loc='upper left',fontsize=10)
    note(ax,'每组各 500 次路过和意向停留。校准减少误选，同时增加漏选。')

    ax=grid[2,0]
    title(ax,'M06    临时封门后的最大绕行样本')
    plan=json.loads((root/'map.json').read_text())
    xy=np.array(plan['centersMm'])/1000
    for a,b,w in plan['doors']:
        ax.plot(*xy[[a,b]].T,color='#b8c9d2' if w>=780 else '#f3decf',linewidth=3)
    k=plan['guide'].index(plan['closed'][0])
    ax.plot(*xy[plan['actual'][k:]].T,color=TEAL,lw=3)
    ax.plot(*xy[plan['guide'][:k+1]].T,color=BLUE,lw=2.5,ls='--')
    ax.scatter(*xy.T,s=21,color=INK,zorder=4)
    ax.scatter(*xy[plan['closed']].mean(axis=0),s=120,marker='x',color=CORAL,lw=3,zorder=5)
    ax.text(0,-2.3,'起点',ha='center');ax.text(*xy[-1]+[0,1],'终点',ha='center')
    ax.set_ylim(-2.6,18);ax.set_xlim(-2,21);ax.axis('off')
    ax.legend([Line2D([0],[0],color=c,ls=ls,lw=2.5) for c,ls in [(BLUE,'--'),(TEAL,'-')]],
              ['已走路线','重新规划'],loc='lower center',ncol=2,fontsize=10)
    note(ax,f"种子 {plan['seed']}。红叉为新封闭的门，该样本额外行程 {plan['extraMm']/1000:.1f} m。")

    ax=grid[2,1]
    title(ax,'M11    合成肌电与开合激活')
    d=table('activation')
    ax.plot(d['ms'],d['signal'],color='#b9cad5',lw=.8,label='合成输入')
    ax.plot(d['ms'],d['envelope'],color=TEAL,lw=2.4,label='归一化包络')
    ax.fill_between(d['ms'],0,d['active'],color=TEAL,alpha=.11)
    ax.legend(loc='lower center',ncol=2,fontsize=10);ax.set_ylim(-1.55,1.6);ax.set_xlabel('时间  /  ms')
    ax.set_ylabel('无量纲')
    note(ax,'50 ms 滑动窗口去除直流分量。浅绿色表示激活，前 49 个样本用于预热。')
    fig.text(.055,.019,'REHAB 12     /     模拟结果不能用于判断治疗效果或设备安全性',fontsize=11,color=TEAL)
    fig.savefig(destination,dpi=130)
    plt.close(fig)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('image',type=Path)
    args=parser.parse_args()
    plot(args.folder,args.image)
