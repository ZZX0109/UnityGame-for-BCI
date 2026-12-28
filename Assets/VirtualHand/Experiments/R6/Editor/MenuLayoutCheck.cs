using System.IO;
using Neuralife.Integration;
using UnityEditor;
using UnityEngine;

namespace Neuralife.R6.Editor
{
    // Exercise the real IMGUI layout, including the partial row after EEG Studio.
    internal sealed class MenuLayoutCheck : EditorWindow
    {
        UnifiedDesk desk;
        Rect[] buttons;

        void OnGUI()
        {
            if(desk)desk.InspectLayout(buttons);
        }

        internal static void Run()
        {
            var window=CreateInstance<MenuLayoutCheck>();
            var go=new GameObject("Desktop menu inspection");
            try
            {
                window.desk=go.AddComponent<UnifiedDesk>();
                window.buttons=new Rect[UnifiedDesk.Paths.Length+6+12];
                window.position=new Rect(2,2,1440,900);
                window.ShowUtility();
                window.SendEvent(new Event{type=EventType.Layout});
                window.SendEvent(new Event{type=EventType.Repaint});
                for(int i=0;i<window.buttons.Length;i++)
                {
                    var r=window.buttons[i];
                    if(r.width<=0 || r.height<=0)
                        throw new InvalidDataException("Missing menu button "+(i+1));
                    for(int j=0;j<i;j++)
                        if(r.Overlaps(window.buttons[j]))
                            throw new InvalidDataException($"Menu buttons {j+1} and {i+1} overlap");
                    Debug.Log($"[MenuLayout] {i+1} {r}");
                }
            }
            finally
            {
                window.Close();
                DestroyImmediate(go);
            }
        }
    }
}
