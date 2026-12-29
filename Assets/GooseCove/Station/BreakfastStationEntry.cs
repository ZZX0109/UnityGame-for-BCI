using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.Wheelchair;

namespace GooseCove.Station
{
    // Explicit desktop demo opt-in only. Other wheelchair entries stay untouched.
    public sealed class BreakfastStationEntry : MonoBehaviour
    {
        WheelchairIndoor room;
        BreakfastStation task;
        string message;
        float until;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded-=SceneReady;
            if (Array.IndexOf(Environment.GetCommandLineArgs(),"--goose-station")>=0)
                SceneManager.sceneLoaded+=SceneReady;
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
        void Update()
        {
            if (!room || room.AtTable) return;
            if (task!=null)
            {
                message=task.Result.status=="completed"?"Breakfast served  |  Drive still locked":"Order cancelled  |  Drive still locked";
                until=Time.unscaledTime+3;
                task=null;
            }
            if (Input.GetKeyDown(KeyCode.B))
            {
                task=BreakfastStation.Enter(room);
                if (task==null) { message="Dock and release the joystick first"; until=Time.unscaledTime+2; }
            }
        }
        void OnGUI()
        {
            if (!room || room.AtTable || room.Authorized) return;
            GUI.Box(new Rect(Screen.width*.5f-205,Screen.height-65,410,40),
                Time.unscaledTime<until ? message : "B   Breakfast order after docking  |  E50 simulation");
        }
    }
}
