using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Neuralife.Wheelchair;

namespace GooseCove.Station
{
    // Explicit desktop demo opt-in only. Other wheelchair entries stay untouched.
    public sealed class BreakfastStationEntry : MonoBehaviour
    {
        WheelchairIndoor room;
        BreakfastStation task;
        GooseCove.Breakfast.BreakfastResult retry;
        string message;
        float until;
        GUIStyle caption;
        Font font;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded-=SceneReady;
            bool requested=Array.IndexOf(Environment.GetCommandLineArgs(),"--goose-station")>=0;
#if UNITY_EDITOR
            requested|=UnityEditor.SessionState.GetBool("GooseCove.StationOnce",false);
            UnityEditor.SessionState.EraseBool("GooseCove.StationOnce");
#endif
            if (requested) SceneManager.sceneLoaded+=SceneReady;
        }
        static void SceneReady(Scene scene,LoadSceneMode mode)
        {
            if (scene.name!="WheelchairIndoor") return;
            var chair=FindObjectOfType<WheelchairIndoor>();
            bool check=Application.isBatchMode &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"--check-goose-entry")>=0;
            if (!chair || !chair.profile.IsE50 || chair.gameObject.scene!=scene)
            {
                if (check) { Debug.LogError("Breakfast entry missing E50 room"); Application.Quit(2); }
                return;
            }
            var host=new GameObject("Breakfast station entry");
            SceneManager.MoveGameObjectToScene(host,scene);
            var entry=host.AddComponent<BreakfastStationEntry>();
            entry.room=chair;
            if (check) entry.StartCoroutine(entry.VerifyStartup());
        }

        // Dedicated Windows batch check. Never start an order, grip a stick or advance the chair.
        System.Collections.IEnumerator VerifyStartup()
        {
            enabled=false;
            for (int i=0;i<8;i++) yield return null;
            var eye=Camera.main;
            bool ready=room && room.isActiveAndEnabled && room.profile.IsE50 && eye &&
                eye.gameObject.scene==gameObject.scene && room.transform.Find("Table") &&
                !room.Authorized && !room.AtTable && task==null;
            Debug.Log("Breakfast entry check: "+(ready ? "PASS E50, camera, table, no drive authority, no order" : "FAIL"));
            Application.Quit(ready ? 0 : 2);
        }
        void Update() => Poll(0);

        // Test devices use an explicit nonzero sample clock and are logged as Synthetic.
        void Poll(long fixtureMs)
        {
            if (!room) return;
            if (room.AtTable) { task?.CapturePointer(fixtureMs); return; }
            if (task!=null)
            {
                var summary=task.Summary;
                bool done=task.Result.status=="completed";
                retry=done?null:summary;
                string key=task.Level==3?"L":task.Level==2?"K":"B";
                message=done && summary!=null ?
                    $"已送达 {summary.confirmed}/{summary.goal}   ·   {summary.activeMs*.001:0.0} 秒   ·   {summary.errorCount} 次失误   ·   回中再握杆" :
                    $"已中止 {summary?.confirmed??0}/{(task.Level==3?2:1)}   ·   松手，空格驻车后按 {key} 重开";
                until=Time.unscaledTime+5;
                task=null;
                return;
            }
            var k=Keyboard.current;
            if (k==null || k.escapeKey.isPressed || k.cKey.wasPressedThisFrame) return;
            int level=k.bKey.wasPressedThisFrame?5:k.kKey.wasPressedThisFrame?2:k.lKey.wasPressedThisFrame?3:0;
            if (level!=0)
            {
                if (!BreakfastStation.EmptyPointer())
                {
                    message="请将鼠标移回窗口，松开左键后再接单";
                    until=Time.unscaledTime+2;
                    return;
                }
                string prior=retry!=null && retry.level==level && retry.session==room.Current.session ?
                    retry.runId : null;
                task=BreakfastStation.TryOrder(room,level,fixtureMs>0,120,prior);
                if (task!=null) retry=null;
                if (task==null) { message="请先靠近桌面，松开摇杆并等到 DOCKED"; until=Time.unscaledTime+2; }
            }
        }
        void OnDestroy() { if (font) Destroy(font); }

        void OnGUI()
        {
            if (!room || room.AtTable || room.Authorized) return;
            if (caption==null)
            {
                font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},20);
                caption=new GUIStyle(GUI.skin.label){font=font,alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold};
            }
            bool note=Time.unscaledTime<until;
            bool ready=room.Task.Docked && room.Current.fresh;
            float scale=Mathf.Min(1f,(Screen.width-16)/704f,Screen.height/560f);
            if (scale<=0) return;
            caption.fontSize=Mathf.Max(9,Mathf.RoundToInt(18*scale));
            float x=Screen.width*.5f-352*scale,y=Screen.height-76*scale;
            var previous=GUI.color;
            void Bar(float left,float width,Color32 c,string text,Color32 ink)
            {
                var rect=new Rect(x+left*scale,y,width*scale,52*scale);
                GUI.color=c;
                GUI.DrawTexture(rect,Texture2D.whiteTexture);
                GUI.color=Color.white;
                caption.normal.textColor=ink;
                GUI.Label(rect,text,caption);
            }
            Color32 cream=new Color32(255,249,233,255),green=new Color32(18,104,89,255);
            Bar(0,180,green,ready?"鹅湾  /  可接单":"鹅湾  /  E50 仿真",cream);
            Bar(180,524,cream,note?message:ready?"B   单杯拿铁      K   推开蓝盒      L   咖啡与吐司":
                "穿过门后右转，在桌前松杆，等到 DOCKED",new Color32(80,47,27,255));
            GUI.color=previous;
        }
    }
}
