using System;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using Neuralife.Rehab;

static partial class Check
{
    static void Scenarios()
    {
        var all=new List<object>();
        foreach(var create in Catalog.All.Values)
        {
            var m=create();var examples=new List<object>();
            void Capture(string label,string script)
            {
                var t=create();t.Playback=true;
                var frames=new List<object>();
                var names=t.Controls.Split('|').Select(c=>c.Split('=')).ToDictionary(c=>c[0],c=>c[1]);
                foreach(string key in Catalog.Keys(script))
                {
                    t.Frame++;
                    t.Step(key,t.Time+100);
                    var c=new Canvas();t.Draw(c);
                    var data=JsonDocument.Parse(t.Json("fixture",examples.Count+1)).RootElement;
                    frames.Add(new{key,action=names.GetValueOrDefault(key,key=="loss"?"断流":"同帧 STOP"),data,marks=c.Items});
                    if(t.Locked || t.Done)break;
                }
                examples.Add(new{label,script,frames});
            }
            Capture("正常",m.Demo);Capture("反例",m.Fault);
            switch(m.Id)
            {
                case "M02":
                    Capture("受限直通","limited direct open roll reach close open back");
                    Capture("同输入镜像","limited mirror open roll reach close open back");
                    Capture("意图辅助","right intent confirm open roll reach close open back");break;
                case "M12":
                    Capture("无辅助",m.Demo.Replace("assist ",""));
                    Capture("观察",m.Demo.Replace("feedback","observe"));
                    Capture("想象",m.Demo.Replace("feedback","imagine"));
                    Capture("持续静息","feedback rest rest rest rest rest rest rest rest rest rest rest");break;
                case "M08":
                    Capture("杯 B","b"+m.Demo.Substring(1));
                    Capture("歧义","ambiguous confirm next");Capture("障碍","a confirm next obstacle");break;
                case "M07":
                    Capture("扫描","scan choose confirm speak");Capture("九格扫描","grid scan choose confirm speak");
                    Capture("九格驻留","grid "+m.Demo);Capture("撤销","scan choose confirm undo speak");break;
                case "M04":
                    Capture("全左","show left skip left skip left skip left skip");
                    Capture("全右","show right skip right skip right skip right skip");
                    Capture("边缘提示","cue "+m.Demo);Capture("音频事件","cue cue "+m.Demo);break;
                case "M05":
                    Capture("零偏差","same show hide match sample confirm reveal");
                    Capture("显示偏移","offset same show hide match sample confirm reveal");
                    Capture("角度偏差","show hide match y turn confirm reveal");break;
                case "M01":
                    Capture("单脚","single left hold lift");Capture("步态回放","replay left hold lift right hold lift");break;
                case "M03":
                    Capture("前倾",m.Demo.Replace("reach","lean"));Capture("转身",m.Demo.Replace("reach","rotate"));
                    Capture("仅头手","partial lean touch lift home");break;
                case "M06":
                    Capture("复行",m.Demo.Replace("guide","recall"));Capture("绕行","detour south east east north pick south west west north");break;
                case "M09":
                    Capture("意图确认","scan on intent tick finish");Capture("未确认离开","lamp on away confirm tick");break;
                case "M11":
                    foreach(var model in new[]{"human","bionic","gripper"})
                    foreach(var size in new[]{"wide","narrow"})
                        Capture(model+" "+size,model+" "+size+" open close hold lift place open");
                    break;
                case "M10":
                    Capture("镜像","neutral left mirror right freeze end");Capture("单侧","neutral left smile end");break;
            }
            all.Add(new{id=m.Id,title=m.Title,examples});
        }
        Console.WriteLine(JsonSerializer.Serialize(all,new JsonSerializerOptions{IncludeFields=true}));
    }
}
