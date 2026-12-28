using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed partial class GloveHud
    {
        GameObject comparisons;
        Text headline,conditions;
        readonly List<Text[]> records=new();
        static readonly string[] measures={"拇指幅度","食指幅度","中指幅度","无名指幅度","小指幅度","保持时间 (s)","达标用时 (s)","离区至张开 (s)","保持波动","非目标联动"};
        void CreateComparison()
        {
            comparisons=Group("Comparison");
            var p=comparisons.transform;
            Panel(p,0,0,1280,720,new Color(.04f,.09f,.2f,.65f)).raycastTarget=true;
            Panel(p,140,49,1000,623,Color.white);
            headline=Label(p,"",184,75,790,44,27,Ink);
            conditions=Label(p,"",184,124,920,33,16,Blue);
            ActionButton(p,"Dismiss","返回结果",961,74,135,43,()=>comparisons.SetActive(false));
            string[] headers={"指标","基线中位数","本次中位数","差值","有效轮次","基线范围","本次范围"};
            int[] left={185,324,455,581,684,807,960};
            int[] width={130,122,122,90,112,144,144};
            for(int row=-1;row<measures.Length;row++)
            {
                float y=213+row*38;
                if(row%2!=0)Panel(p,173,y,934,38,row==-1?Pale:Col("F4F7FC"));
                var labels=new Text[left.Length];
                for(int j=0;j<labels.Length;j++)
                    labels[j]=Label(p,row==-1?headers[j]:"",left[j],y,width[j],38,16,row==-1||j==2?Blue:Ink,j>0);
                if(row>=0)records.Add(labels);
            }
            Label(p,"单指幅度仅取该指轮次   ·   保持包含达标后持续时间   ·   差值为本次减基线，不用于疗效判断",184,606,910,36,16,Ink);
            comparisons.SetActive(false);
        }
        void ShowComparison(string path)
        {
            if(!comparisons)CreateComparison();
            var lines=File.ReadAllLines(path);
            headline.text=(Measured?"只读对照":"模拟对照")+"    /    "+names[(int)info.task]+"    ·    "+info.subject;
            conditions.text="基线 "+Path.GetFileName(baselineFolder)+"   /   本次 "+info.id;
            foreach(var row in records)foreach(var cell in row)cell.text="";
            for(int i=0;i<lines.Length-1 && i<records.Count;i++)
            {
                var r=lines[i+1].Split(',');
                var row=records[i];row[0].text=measures[i];
                if(r[1]=="unavailable"){row[1].text="样本不足";continue;}
                string Number(int field)=>double.Parse(r[field],CultureInfo.InvariantCulture).ToString(field==3?"+0.000;-0.000;0.000":"0.000");
                row[1].text=Number(1);row[2].text=Number(2);row[3].text=Number(3);
                row[4].text=r[4]+" / "+r[5];
                row[5].text=Number(6)+" – "+Number(7);row[6].text=Number(8)+" – "+Number(9);
                if(i==0)conditions.text+="    中断 "+r[10]+" / "+r[11];
            }
            comparisons.SetActive(true);
        }
    }
}
