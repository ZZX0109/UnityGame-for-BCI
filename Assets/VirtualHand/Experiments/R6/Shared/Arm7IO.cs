using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using UnityEngine;
using static Neuralife.Integration.Arm7;

namespace Neuralife.Integration
{
    // Numeric JSON reader for arm7/1. JsonUtility drops nested coordinates and
    // substitutes zero for missing primitives. Reject those cases before playback.
    internal sealed class ArmValue
    {
        readonly object value;
        ArmValue(object obj){value=obj;}
        public ArmValue this[string key] {
            get {
                if(value is Dictionary<string,ArmValue> map&&map.TryGetValue(key,out var item))return item;
                throw new InvalidDataException("missing "+key);
            }
        }
        public string Text=>value as string??throw new InvalidDataException("string");
        public double Num=>value is double n?n:throw new InvalidDataException("number");
        public bool Flag=>value is bool b?b:throw new InvalidDataException("boolean");
        public ArmValue[] List(int count=-1){
            var a=value as ArmValue[];
            Require(a!=null&&(count<0||a.Length==count),"array length");return a;
        }
        public double[] Vec(int n)=>List(n).Select(v=>v.Num).ToArray();
        public static ArmValue Read(string s)
        {
            int i=0;
            char Peek()=>i<s.Length?s[i]:'\0';
            void Space(){while(" \n\t\r".IndexOf(Peek())>=0)i++;}
            bool Eat(char c){Space();if(Peek()!=c)return false;i++;return true;}
            string Str(){
                Require(Eat('"'),"string");
                var str=new StringBuilder();
                while(Peek()!='"'){
                    char c=Peek();Require(c>=32,"control");i++;
                    if(c=='\\'){
                        c=Peek();i++;
                        if(c=='u'){c=(char)ushort.Parse(s.Substring(i,4),NumberStyles.HexNumber);i+=4;}
                        else {int x="\"\\/bfnrt".IndexOf(c);Require(x>=0,"escape");c="\"\\/\b\f\n\r\t"[x];}
                    }
                    str.Append(c);
                }
                i++;return str.ToString();
            }
            void Digits(){int k=i;while(Peek()>='0'&&Peek()<='9')i++;Require(i>k,"digits");}
            ArmValue Parse(int depth){
                Require(depth<24,"nesting");
                if(Eat('{')){
                    var map=new Dictionary<string,ArmValue>();
                    if(!Eat('}')){
                        do{
                            string k=Str();Require(!map.ContainsKey(k)&&Eat(':'),"duplicate or invalid key");
                            map.Add(k,Parse(depth+1));
                        }while(Eat(','));
                        Require(Eat('}'),"object");
                    }
                    return new ArmValue(map);
                }
                if(Eat('[')){
                    var a=new List<ArmValue>();
                    if(!Eat(']')){
                        do{a.Add(Parse(depth+1));}while(Eat(','));
                        Require(Eat(']'),"array");
                    }
                    return new ArmValue(a.ToArray());
                }
                if(Peek()=='"')return new ArmValue(Str());
                if(Peek()=='t'||Peek()=='f'||Peek()=='n'){
                    string word=Peek()=='t'?"true":Peek()=='f'?"false":"null";
                    Require(string.CompareOrdinal(s,i,word,0,word.Length)==0,"literal");i+=word.Length;
                    if(word=="null")return new ArmValue(null);
                    return new ArmValue(word=="true");
                }
                int start=i;
                if(Peek()=='-')i++;
                if(Peek()=='0')i++;else Digits();
                if(Peek()=='.'){i++;Digits();}
                if(Peek()=='e'||Peek()=='E'){i++;if(Peek()=='+'||Peek()=='-')i++;Digits();}
                double num=double.Parse(s.Substring(start,i-start),NumberStyles.Float,CultureInfo.InvariantCulture);
                Require(!double.IsInfinity(num)&&!double.IsNaN(num),"finite");return new ArmValue(num);
            }
            var root=Parse(0);Space();Require(i==s.Length,"trailing data");return root;
        }
    }

    public sealed class Arm7Run
    {
        public string Label,Mode,Origin,SourceHash;
        public Profile Profile;
        public Frame[] Rows,Bare;
        public int Side=>Rows[0].side;
        public static string Resource(string key)=>Resources.Load<TextAsset>("Arm7/"+key).text;
        static Profile Config(ArmValue d)
        {
            var p=new Profile{lengths_m=d["lengths_m"].Vec(3),masses_kg=d["masses_kg"].Vec(3),
                radii_m=d["radii_m"].Vec(3),com_fraction=d["com_fraction"].Vec(3),strength_scale=d["strength_scale"].Vec(7),
                support_fraction=d["support_fraction"].Num,support_cap_n=d["support_cap_n"].Num,
                fatigue_per_s=d["fatigue_per_s"].Num,recovery_per_s=d["recovery_per_s"].Num};
            p.Check();return p;
        }
        static int ReadSide(ArmValue d){
            double s=d["side"].Num;Require(s==1||s==2,"side");return (int)s;
        }
        static void SampleFields(ArmValue d,Sample s){
            s.t_s=d["t_s"].Num;s.support_n=d["support_n"].Num;
            s.q_rad=d["q_rad"].Vec(7);s.dq_rad_s=d["dq_rad_s"].Vec(7);s.ddq_rad_s2=d["ddq_rad_s2"].Vec(7);s.Check();
        }
        public static Arm7Run Solve(string key)=>Solve(key,Resource(key),Resource("profile"));
        public static Arm7Run Solve(string key,string raw,string profile,bool forecast=false)
        {
            var doc=ArmValue.Read(raw);int side=ReadSide(doc);var p=Config(ArmValue.Read(profile));
            Require(doc["schema"].Text=="arm7-trial/1"&&doc["origin"].Text=="synthetic","synthetic only");
            var solver=new Solver(key,p,side,doc["payload_kg"].Num);
            var zero=new Solver("zero",p,side,doc["payload_kg"].Num);
            solver.Forecast=zero.Forecast=forecast;
            var frames=doc["frames"].List();Require(frames.Length>0,"empty");
            var result=new Arm7Run{Label=key,Origin="synthetic",Mode=forecast?"L3 B experimental":"L3 C# causal",Profile=p,
                SourceHash=BCup.Digest(Encoding.UTF8.GetBytes(raw)),Rows=new Frame[frames.Length],Bare=new Frame[frames.Length]};
            for(int i=0;i<frames.Length;i++){
                var s=new Sample();SampleFields(frames[i],s);
                result.Rows[i]=solver.Step(s);result.Bare[i]=zero.Step(s,true);
            }
            return result;
        }
        public static Arm7Run Import(string key,string path)
        {
            Require(new FileInfo(path).Length<=32*1024*1024,"file size");
            var raw=File.ReadAllBytes(path);var d=ArmValue.Read(new UTF8Encoding(false,true).GetString(raw).TrimStart('\uFEFF'));
            int side=ReadSide(d);var p=Config(d["parameters"]);
            string mode=d["mode"].Text,origin=d["origin"].Text;
            Require(d["model"].Text=="arm7/1"&&d["balance_tolerance_nm"].Num==.05&&
                (origin=="synthetic"||origin=="recording")&&(mode=="causal"||mode=="preview"&&origin=="synthetic")&&
                d["channels"].List(7).Select(v=>v.Text).SequenceEqual(Names),"schema / mode / channels");
            var rows=d["rows"].List();Require(rows.Length>0,"empty");
            var run=new Arm7Run{Label=key,Mode="L1 "+mode,Origin=origin,Profile=p,SourceHash=BCup.Digest(raw),
                Rows=new Frame[rows.Length],Bare=new Frame[rows.Length]};
            var zero=new Solver("zero",p,side,rows[0]["payload_kg"].Num);
            for(int i=0;i<rows.Length;i++)
            {
                var v=rows[i];
                var f=run.Rows[i]=new Frame{@case=key,index=i,side=side,payload_kg=v["payload_kg"].Num,
                    joints_m=v["joints_m"].List(4).SelectMany(x=>x.Vec(3)).ToArray(),
                    support_point_m=v["support_point_m"].Vec(3),unassisted_nm=v["unassisted_nm"].Vec(7),
                    required_nm=v["required_nm"].Vec(7),residual_nm=v["residual_nm"].Vec(7),
                    feasible=v["feasible"].Flag,balanced=v["balanced"].Flag,
                    activation=new double[14],fatigue=new double[14],force_n=new double[14]};
                SampleFields(v,f);
                Require(f.payload_kg==run.Rows[0].payload_kg&&f.balanced==f.residual_nm.All(x=>Math.Abs(x)<=.05),"load or balance");
                var m=v["muscles"].List(14);
                f.h=v["support_moment_arm_m"].Vec(7);
                f.excite=m.Select(x=>x["excitation"].Num).ToArray();f.length=m.Select(x=>x["length_m"].Num).ToArray();
                f.speed=m.Select(x=>x["speed_m_s"].Num).ToArray();f.passive=m.Select(x=>x["passive_n"].Num).ToArray();
                f.capacity=m.Select(x=>x["capacity_n"].Num).ToArray();
                for(int j=0;j<14;j++){
                    Require(m[j]["name"].Text==Names[j/2]+(j%2==0?"+":"-")&&m[j]["joint"].Num==j/2,"muscle order");
                    f.activation[j]=m[j]["activation"].Num;f.fatigue[j]=m[j]["fatigue"].Num;f.force_n[j]=m[j]["force_n"].Num;
                    Require(In(f.activation[j],0,1)&&In(f.fatigue[j],0,1)&&f.force_n[j]>=0,"muscle range");
                }
                run.Bare[i]=zero.Step(f,true);
            }
            return run;
        }
        public void Audit(string file)=>File.WriteAllLines(file,Rows.Select(f=>JsonUtility.ToJson(f)),new UTF8Encoding(false));
    }
}
