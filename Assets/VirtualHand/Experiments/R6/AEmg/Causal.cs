using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
namespace Neuralife.R6
{
    // Private local 8-channel records, 7-class multinomial linear model. Milliseconds.
    public sealed class Causal
    {
        readonly Queue<double[]> window=new Queue<double[]>();
        readonly double[] mean,scale;
        readonly double[][] weights;
        readonly double[][] hidden;
        readonly double[] normalized=new double[24], units;
        public bool UsesNetwork=>hidden!=null;
        readonly double[] cut;
        int previous,dwell;
        public int Prediction,Decision;
        public double Confidence,Last=-1,Due,Level;
        public readonly double[] Features=new double[24], Scores=new double[7];
        public bool Stopped;
        double closingSince=-1,decisionMs=-1;
        public bool ConfirmedFist=>!Stopped&&Decision==2&&closingSince>=0&&decisionMs-closingSince>=200;
        // Check the simulation clock even while the next packet is still in the future.
        public bool Current(double now){
            if(Stopped)return false;
            if(!(Last>=0&&now>=Last&&now-Last<=20)){Stop();return false;}
            return true;
        }
        public Causal(double[] mean,double[] scale,double[][] weights,double[] cut,double[][] hidden=null)
        {
            this.hidden=hidden;units=hidden==null?null:new double[hidden.Length];
            if(cut.Length!=4||!(cut[0]>=0&&cut[0]<=1&&cut[1]>=0&&cut[1]<=1&&cut[3]>=0&&cut[3]<=1&&cut[2]>=1&&cut[2]<=32&&cut[2]%1==0))throw new FormatException("thresholds");
            this.mean=mean;this.scale=scale;this.weights=weights;this.cut=cut;
            for(int i=0;i<24;i++)if(!(scale[i]>0))throw new FormatException("scale");
        }
        public static double[] Parse(string line,int n)
        {
            if(line==null)throw new EndOfStreamException();
            var parts=line.Split(',');
            if(parts.Length!=n)throw new FormatException("width");
            double[] result=new double[n];
            for(int i=0;i<n;i++){
                result[i]=double.Parse(parts[i],CultureInfo.InvariantCulture);
                if(double.IsNaN(result[i])||double.IsInfinity(result[i]))throw new FormatException("nonfinite");
            }
            return result;
        }
        public static Causal Read(TextReader f)
        {
            var header=f.ReadLine();
            int count=header=="r61.local.relu,48"?48:header=="r61.local.relu,96"?96:0;
            if(count==0&&header!="r61.local.8x7")throw new FormatException("model");
            var m=Parse(f.ReadLine(),24);var s=Parse(f.ReadLine(),24);
            var hidden=count==0?null:new double[count][];
            for(int i=0;i<count;i++)hidden[i]=Parse(f.ReadLine(),25);
            var weights=new double[7][];
            for(int i=0;i<7;i++)weights[i]=Parse(f.ReadLine(),count==0?25:count+1);
            return new Causal(m,s,weights,Parse(f.ReadLine(),4),hidden);
        }
        public void Stop(){Stopped=true;Prediction=Decision=dwell=previous=0;Level=Confidence=0;window.Clear();}
        public void Feed(double[] row)
        {
            if(Stopped)return;
            if(row==null||row.Length!=9||!(row[0]>=0&&row[0]>Last&&row[0]<1e12)||(Last>=0&&row[0]-Last>20)){Stop();return;}
            for(int i=1;i<9;i++)if(!(Math.Abs(row[i])<=1e6)){Stop();return;}
            Last=row[0];
            if(window.Count==0)Due=Last+200;
            // Rows outside the half-open window can be reused. The caller may
            // mutate its input immediately, so always keep a private snapshot.
            double[] slot=null;
            while(window.Count>0 && window.Peek()[0]<=Last-200)slot=window.Dequeue();
            slot??=new double[9];
            Array.Copy(row,slot,9);
            window.Enqueue(slot);
            if(Last<Due)return;
            Due+=50;
            if(window.Count<10){Stop();return;}
            Level=0;
            for(int j=0;j<8;j++){
                double avg=0,sum=0,mav=0,length=0,last=0;int c=0;
                foreach(var p in window)avg+=p[j+1]/window.Count;
                foreach(var p in window){
                    double d=p[j+1]-avg;sum+=d*d;mav+=Math.Abs(d);
                    if(c++>0)length+=Math.Abs(d-last);last=d;
                }
                if(length==0){Stop();return;}
                Features[j]=Math.Sqrt(sum/c);Features[j+8]=mav/c;Features[j+16]=length;
                Level+=Features[j]/8;
            }
            for(int i=0;i<24;i++) normalized[i]=(Features[i]-mean[i])/scale[i];
            double[] input=normalized;
            if(hidden!=null){
                for(int j=0;j<hidden.Length;j++){
                    double value=hidden[j][24];
                    for(int i=0;i<24;i++)value+=normalized[i]*hidden[j][i];
                    if(double.IsInfinity(value)||double.IsNaN(value)){Stop();return;}
                    units[j]=Math.Max(0,value);
                }
                input=units;
            }
            Prediction=1;
            for(int k=0;k<7;k++){
                Scores[k]=weights[k][input.Length];
                for(int i=0;i<input.Length;i++)Scores[k]+=input[i]*weights[k][i];
                if(double.IsNaN(Scores[k])||double.IsInfinity(Scores[k])){Stop();return;}
                if(Scores[k]>Scores[Prediction-1])Prediction=k+1;
            }
            double total=0;
            foreach(var score in Scores)total+=Math.Exp(score-Scores[Prediction-1]);
            Confidence=1/total;
            double threshold=Prediction==2?cut[3]:cut[0];
            if(Decision==Prediction)threshold=Math.Min(threshold,cut[1]);
            int label=Confidence>=threshold?Prediction:0;
            dwell=label>0&&label==previous?dwell+1:1;previous=label;
            Decision=dwell>=(label==2?2:cut[2])?label:0;
            decisionMs=Last;
            if(Decision!=2)closingSince=-1;
            else if(closingSince<0)closingSince=Last;
        }
    }
}
