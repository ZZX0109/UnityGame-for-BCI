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
            if (!chair || !chair.profile.IsE50 || chair.gameObject.scene!=scene) return;
            var host=new GameObject("Breakfast station entry");
            SceneManager.MoveGameObjectToScene(host,scene);
            host.AddComponent<BreakfastStationEntry>().room=chair;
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
