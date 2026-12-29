using UnityEngine;
using UnityEngine.SceneManagement;

namespace GooseCove.Breakfast
{
    public sealed partial class BreakfastTable
    {
        const int Cocoa=0x55331f, Roast=0x80502c, Cream=0xfff9e9, Mint=0x147968, Aqua=0xb8e5ce,
            Gold=0xffc844, Peach=0xffe7bd, Coral=0xb7432d;
        Font font;
        GUIStyle type;
        long feedbackUntil;
        float Scale => Mathf.Min(Screen.width/1440f,Screen.height/810f);
        Vector2 Corner => new Vector2((Screen.width-1440*Scale)*.5f,(Screen.height-810*Scale)*.5f);

        static Color C(int hex, byte a=255) => new Color32((byte)(hex>>16),(byte)(hex>>8),(byte)hex,a);

        static void Fill(float x,float y,float w,float h,int color,float radius=0,byte alpha=255)
            => GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture,ScaleMode.StretchToFill,
                true,0,C(color,alpha),0,radius);
        static void Dot(float x,float y,float r,int c) => Fill(x-r,y-r,r*2,r*2,c,r);
        static void Card(float x,float y,float w,float h,int c= Cream,float r=23)
        {
            Fill(x,y+6,w,h,0x8a491c,r,74);
            Fill(x,y+3,w,h,0xba7544,r);
            Fill(x,y,w,h,c,r);
        }

        void Text(float x,float y,float w,float h,string s,int size,int color=Cocoa,bool bold=true,
            TextAnchor anchor=TextAnchor.MiddleCenter)
        {
            type.fontSize=size;
            type.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
            type.normal.textColor=C(color);
            type.alignment=anchor;
            GUI.Label(new Rect(x,y,w,h),s,type);
        }

        bool Button(int x,int y,int w,int h,string s, int bg=Mint,int fg=Cream,int size=22)
        {
            var rect = new Rect(x,y,w,h);
            bool hover = rect.Contains(Event.current.mousePosition);
            Fill(x,y+3,w,h,Cocoa,h*.4f,80);
            Fill(x,y,w,h,bg,h*.4f);
            if (hover) Fill(x,y,w,h,0xffffff,h*.4f,40);
            Text(x,y-1,w,h,s,size,fg);
            return GUI.Button(rect,GUIContent.none,GUIStyle.none);
        }

        static void Goose(int x,int y)
        {
            Dot(x,y,32,0xf5ac32);
            Dot(x,y-2,31,Gold);
            Fill(x-16,y-8,19,30,0xfffdf1,8);
            Dot(x-5,y-8,15,0xfffdf1);
            Fill(x+2,y-8,20,10,0xf48029,5);
            Dot(x-3,y-12,2.5f,Cocoa);
            Dot(x-12,y-5,3,0xffb992);
            Fill(x-20,y+7,27,8,Mint,4);
            Fill(x-5,y+9,7,14,Mint,3);
        }

        static void SmallItem(int x,int y,bool bread)
        {
            if (bread)
            {
                Fill(x-19,y-15,38,35,0xc77431,7);
                Fill(x-22,y-21,44,21,0xc77431,10);
                Fill(x-15,y-12,30,28,0xffdb88,5);
                Fill(x-18,y-17,36,16,0xffdb88,8);
                Fill(x-6,y-4,13,11,0xfff3ba,3);
            }
            else
            {
                Dot(x+15,y,12,Mint);
                Dot(x+15,y,7,Cream);
                Fill(x-20,y-13,38,32,Mint,10);
                Fill(x-20,y-9,38,9,0xfff4d1);
                Fill(x-21,y-18,40,13,Mint,6);
                Fill(x-17,y-15,32,7,0x8c4628,4);
                Fill(x-9,y-13,16,3,0xffe8c1,2);
            }
        }

        void Ticket()
        {
            int x=858,y=176;
            Card(x,y,369,95,Cream,13);
            Fill(x+15,y+14,7,66,Gold,3);
            Text(x+32,y+14,73,23,"本单",18,Roast);
            Text(x+28,y+40,82,34,Game.Count+" / "+Game.Goal,24,Mint);
            for(int i=0;i<9;i++) Fill(x+121,y+15+i*8,2,4,0xe9c899);
            for(int i=0;i<Game.Goal;i++)
            {
                int offset=x+164+i*100;
                bool done=i<Game.Count;
                Dot(offset,y+46,31,done?Aqua:Peach);
                SmallItem(offset,y+46,i==1);
                if (done)
                {
                    Dot(offset+20,y+66,12,Mint);
                    Text(offset+10,y+53,20,24,"✓",16,Cream);
                }
                if (Game.Goal==2)
                    Text(offset+33,y+23,42,46,(i+1).ToString(),19,i==Game.Count?Mint:Roast);
            }
            if (Game.Goal==1) Text(x+199,y+21,145,49,"拿铁咖啡",25);
            Fill(x+142,y-10,87,20,0xffd365,2,223);
        }

        internal bool OverHud(Vector2 mouse)
        {
            if(stationPointer)return false;
            var p = (new Vector2(mouse.x,Screen.height-mouse.y)-Corner)/Scale;
            return (level==5 && new Rect(916,294,260,47).Contains(p)) ||
                p.y<119 || p.y>687 || (p.x>=855 && p.x<=1234 && p.y>=162 && p.y<=282);
        }

        string Guide()
        {
            if (level==5 && !docked) return "按 D 模拟已停稳并锁定驾驶，再接单";
            if (Now<feedbackUntil)
            {
                switch(Game.Reason)
                {
                    case "wrong_item": return Game.Target==Food.Cup?"这件不在本单里，先拿条纹咖啡杯":"还差一片黄油吐司";
                    case "duplicate": return "咖啡已经送到，请拿黄油吐司";
                    case "early": return "松得太早了，按住杯身，等它离桌";
                    case "blocked": return "蓝盒挡住杯子了，先向右推开它";
                    case "brace": case "brace_lost": return "先按住 Shift 扶托盘，放稳后再松开";
                    case "bounds": case "wrong_area": case "fell": return "没放进对应区域，瞄准垫子中心再松手";
                    case "timeout": case "tracking_lost": return "操作已中断，重新按住物品即可再试";
                    case "collision": return "碰到茶盒了，等物品抬高后再移动";
                    case "open_first": return "先松开鼠标，把指针移到咖啡杯上";
                }
            }
            if (Game.State==Step.Settling) return level==4?"继续扶住托盘，等咖啡放稳":"正在落稳，请稍等";
            if (Game.State==Step.Holding)
            {
                if (Game.Inside) return "位置正确，松开左键放下";
                if (!Game.Lifted) return "继续按住，等杯底离桌";
                return level==0?"把杯子放回原处":Game.Target==Food.Cup?"把指针对准绿色杯垫，再松开左键":"拖到方形吐司垫，松开左键";
            }
            if (level==0) return Game.Ready?"按住咖啡杯抬起，再放回杯垫":"松开左键，把指针移到咖啡杯上";
            if (Game.Blocked) return "按住蓝盒向右拖，给咖啡杯让路";
            if (level==4 && !braced) return "按住 Shift 模拟另一只手扶托盘";
            if (Game.Target==Food.Bread) return "再把黄油吐司拖到方垫上";
            return "按住条纹咖啡杯，拖到绿色杯垫上";
        }

        void Next() => Stage(level==4 && !swapped ? 4 : level==5 ? 0 : level+1);

        void OnGUI()
        {
            if (view==null || stationPointer || external!=null || Scale<=0) return;
            if (type==null)
            {
                font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},26);
                type=new GUIStyle {font=font,richText=false,clipping=TextClipping.Clip};
            }
            var old=GUI.matrix;
            GUI.matrix=Matrix4x4.TRS(Corner,Quaternion.identity,new Vector3(Scale,Scale,1));
            bool modal=paused || Game.Terminal;
            GUI.enabled=!modal;
            Card(39,29,356,80);
            Goose(84,69);
            Text(123,34,154,68,"鹅湾收纳社",26);
            Fill(288,52,2,34,0xe1bc83);
            Text(297,40,90,58,"早餐配单",20,Mint);
            Card(529,29,382,80);
            if (Button(541,41,58,55,"‹",Peach,Roast,38) && !Game.Busy) Stage(level-1);
            if (Button(841,41,58,55,"›",Peach,Roast,38) && !Game.Busy) Stage(level+1);
            Text(600,38,76,59,level.ToString("00"),28,Mint);
            Text(674,38,149,59,Titles[level],26);
            Card(1085,29,316,80);
            if (Button(1097,41,90,55,"重开",Peach,Roast)) Restart();
            if (Button(1198,41,90,55,"暂停",Peach,Roast)) Pause(true,"paused");
            if (Button(1299,41,90,55,"设置")) { Pause(true,"paused"); menu=paused; }
            Ticket();
            if (level==5)
            {
                if (Button(916,294,260,47,docked?"模拟锁定中 · D 撤销":"D  模拟驻车",docked?Mint:Coral))
                    docked=!docked;
            }
            bool showClassic=Application.CanStreamedLevelBeLoaded("GooseClassic");
            if (showClassic && Button(40,709,181,65,"经典收纳",Cream,Roast,23) && !Game.Busy)
            {
                RequestEnd();
                SceneManager.LoadScene("GooseClassic");
            }
            Card(304,696,832,86);
            Fill(324,712,52,54,Game.Inside?Mint:Gold,18);
            Fill(339,720,23,36,Cream,11);
            Fill(349,725,3,9,Roast,1);
            Fill(340,736,21,2,Roast);
            Text(386,706,675,64,captions?Guide():"鼠标练习",25,
                Now<feedbackUntil?Coral:Cocoa,true,TextAnchor.MiddleLeft);
            for(int i=0;i<3;i++)
            {
                int stage=Game.Blocked?0:Game.Lifted?2:1;
                Dot(1048+i*28,739,8,i<=stage?Mint:0xf2dcba);
            }
            Card(1192,704,209,71);
            Text(1197,713,69,50,"鼠标",19,Roast);
            if (Button(1268,713,120,51,hand==1?"右手":"左手",Mint,Cream,21) && !Game.Busy)
            { hand=1-hand; Restart(); }
            GUI.enabled=true;
            if (modal) Overlay();
            GUI.matrix=old;
        }

        void Overlay()
        {
            Fill(-2500,-2000,6440,4810,0x341c10,122,115);
            if (menu)
            {
                Card(415,132,610,546);
                Text(458,161,525,57,"练习设置",32);
                Text(448,222,542,44,"鼠标模拟  /  "+(hand==1?"右手":"左手")+"  /  固定种子 "+seed,21,Roast,false);
                if (Button(464,288,160,58,"图示 "+(pictures?"开":"关"),pictures?Mint:Roast)) pictures=!pictures;
                if (Button(640,288,160,58,"文字 "+(captions?"开":"关"),captions?Mint:Roast)) captions=!captions;
                if (Button(816,288,160,58,"音效 "+(sound?"开":"关"),sound?Mint:Roast)) sound=!sound;
                string title=layout==Layout.Clear?"无遮挡":layout==Layout.Side?"侧面可拿":"必须推开";
                if (Button(465,374,244,56,title+"  ›",Peach,Roast) && level!=2 && level!=0)
                { layout=(Layout)(((int)layout+1)%3); Restart(); }
                if (Button(731,374,244,56,"换种子  ›",Peach,Roast))
                { seed=seed==73?74:seed==74?75:73; Restart(); }
                Text(450,448,540,39,level==2 || level==0?"本关布局固定，换种子会重新开局":"更换布局或种子会重新开局",19,Roast,false);
                Text(450,487,540,39,"R 重开      N 换关      H 提示      空格 暂停",19,Roast,false);
                if (Button(528,558,384,66,"继续练习")) Pause(false,"resume");
                return;
            }
            bool win=Game.State==Step.Complete;
            Card(445,217,550,376);
            Goose(720,273);
            Text(465,316,510,60,paused?"暂停中":win?"配单完成！":"订单已中止",36,win?Mint:Cocoa);
            string line=paused?"恢复后从桌面重新拿取":win?
                Game.Count+" 件已放稳    ·    共尝试 "+Game.Attempts+" 次":"驻车许可已失效，请重新开局";
            if (win && level==5) line="模拟订单已保存，空手结束，等待接管";
            Text(455,392,530,53,line,23,Roast,false);
            if (Button(487,481,209,66,"重新开始",Peach,Roast)) Restart();
            if (Button(721,481,231,66,paused?"继续":win?(level==4&&!swapped?"交换双手":level==5?"返回练习":"下一关"):"再试一次"))
            {
                if (paused) Pause(false,"resume");
                else if (win) Next();
                else Restart();
            }
        }
    }
}
