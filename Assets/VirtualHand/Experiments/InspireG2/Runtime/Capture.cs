using System;
using System.IO;
using System.Collections;
using UnityEngine;
namespace Neuralife.G2
{
    public partial class InspireLab
    {
        IEnumerator Start()
        {
            if(Application.platform!=RuntimePlatform.WindowsPlayer)yield break;
            var args=Environment.GetCommandLineArgs();
            if(Array.IndexOf(args,"-g2-arm")>=0)StartAdaptive(0,.044f,0,false,true);
            int i=Array.IndexOf(args,"-g2-capture");
            if(i<0||i+1>=args.Length)yield break;
            string path=args[i+1];Directory.CreateDirectory(path);
            Application.runInBackground=true;
            yield return new WaitForSecondsRealtime(4f);
            Switch(Feed.Manual);knobs=new float[13];paused=true;
            for(int j=0;j<50;j++)Advance();
            foreach(string name in new[]{"open","pinch","foam","offline","points","edge","pinch_ik","tripod","cylinder","release","lift","carry","let_go","landed","wrap_lift","sliding","dropped",
                "hand_ball","hand_shift","hand_turn","hand_block","hand_drum","hand_open","roll","drum","impact","box",
                "seq_rest","seq_grip","seq_carry","seq_swap","seq_spin","seq_release","seq_mesh","seq_mesh_hold","seq_bead","seq_bead_swap","seq_bead_turn","seq_bead_release",
                "five_ready","five_close","five_lift","five_turn","five_down","five_done","five_ellipse","five_waist","five_prism","five_rim","arm_full","arm_close","arm_carry","arm_turn","arm_place","arm_waist","arm_lock","arm_plate"})
            {
                if(Array.IndexOf(args,"-arm-only")>=0&&!name.StartsWith("arm_"))continue;
                if(name=="pinch")SetPinch(.97f);
                if(name=="foam")
                {
                    SetPinch(0);
                    for(int j=0;j<45;j++)Advance();
                    setup.fixture=Fixture.Foam;
                    for(int j=0;j<70;j++){SetPinch(j/69f);Advance();}
                }
                if(name=="offline")setup.offline=true;
                if(name=="points"){setup=new Setup();Switch(Feed.Points);paused=true;for(int j=0;j<115;j++)Advance();}
                if(name=="edge"||name=="pinch_ik"||name=="tripod"||name=="cylinder")
                {
                    setup=new Setup();Switch(Feed.Manual);paused=true;
                    Trial(name=="edge"?"Approach":name=="cylinder"?"Open":"Start");
                    for(int j=0;j<36;j++)Advance();
                    Trial(name=="edge"?"Edge":name=="tripod"?"Tripod":name=="pinch_ik"?"Pinch":"Wrap");
                    ResetView(name=="cylinder"?32:name=="tripod"?12:58,name!="cylinder");
                    if(name=="cylinder")view.distance=.165f;
                }
                if(name=="release")Trial("Release");
                void Move(int frames){for(int t=0;t<frames;t++)Advance();}
                if(name.StartsWith("arm_"))
                {
                    if(name=="arm_full"){StartAdaptive(0,.044f,0,false,true);paused=true;Move(18);AutoPick();}
                    if(name=="arm_close"){Move(143);ArmCamera(2);ghost=false;}
                    if(name=="arm_carry"){Move(113);ArmCamera(0);armTab=1;}
                    if(name=="arm_turn"){Move(92);ArmCamera(1);armTab=0;}
                    if(name=="arm_place"){Move(322);ArmCamera(0);}
                    if(name=="arm_waist"){StartAdaptive(3,.044f,0,false,true);paused=true;Move(18);AutoPick();Move(250);ArmCamera(2);ghost=false;view.yaw=-61;view.pitch=10;}
                    if(name=="arm_lock"){ghost=true;ArmFault(1);paused=true;Move(4);armTab=3;ArmCamera(1);}
                    if(name=="arm_plate"){StartAdaptive(0,.044f,0,false,true);paused=true;Move(18);ArmFault(2);paused=true;Move(60);armTab=3;ArmCamera(0);}
                    Debug.Log("[Arm] "+name+" "+shown.setup.request+" "+shown.solid.arm.stop+" "+shown.solid.item.p.ToString("F5")+" "+shown.solid.padMask+" "+notice);
                }
                else if(name.StartsWith("five_"))
                {
                    void Begin(int profile,float diameter,float angle,bool gate=false)
                    {
                        StartAdaptive(profile,diameter,angle,gate);paused=true;Move(16);AutoPick();
                    }
                    if(name=="five_ready")Begin(0,.044f,0);
                    if(name=="five_close")Move(144);
                    if(name=="five_lift"){Move(78);AdaptiveCamera(true);}
                    if(name=="five_turn"){Move(132);AdaptiveCamera(false);}
                    if(name=="five_down")Move(190);
                    if(name=="five_done")Move(140);
                    if(name=="five_ellipse"){Begin(1,.038f,25);Move(246);}
                    if(name=="five_waist"){Begin(3,.046f,12);Move(294);AdaptiveCamera(true);}
                    if(name=="five_prism"){Begin(4,.040f,-18);Move(373);}
                    if(name=="five_rim")
                    {
                        Begin(2,.041f,0,true);Move(225);
                        ManualGoal(new Vector3(.074f,-.042f,.10f),Vector3.zero,true);Move(64);
                        ManualGoal(new Vector3(.074f,.117f,.10f),Vector3.zero,true);
                        for(int tick=0;tick<85&&!shown.solid.wall;tick++)Move(1);
                        view.yaw=32;view.pitch=23;
                    }
                    Debug.Log("[R6] "+name+" "+JsonUtility.ToJson(shown.solid));
                }
                else if(name.StartsWith("seq_"))
                {
                    if(name=="seq_rest"||name=="seq_mesh")
                    {
                        StartHandling(name=="seq_mesh",Vector3.zero);paused=true;Move(20);Guide();
                    }
                    if(name=="seq_bead")
                    {
                        StartHandling(Arena.Bead,Vector3.zero);paused=true;Move(20);Guide();
                    }
                    if(name=="seq_bead_swap"){Move(486);HandlingCamera(true);}
                    if(name=="seq_bead_turn")Move(1196);
                    if(name=="seq_bead_release"){Move(200);HandlingCamera(false);}
                    if(name=="seq_grip")Move(143);
                    if(name=="seq_carry")Move(131);
                    if(name=="seq_swap"){Move(212);HandlingCamera(true);}
                    if(name=="seq_spin")Move(1196);
                    if(name=="seq_release"){Move(200);HandlingCamera(false);}
                    if(name=="seq_mesh_hold"){Move(478);HandlingCamera(true);}
                    Debug.Log("[R5] "+name+" "+JsonUtility.ToJson(shown.solid));
                }
                else if(name.StartsWith("hand_"))
                {
                    if(name=="hand_shift"){SetFingerGoal(6,0);Move(65);}
                    else if(name=="hand_open"){SetFingerGoal(0,18,true);Move(55);SolidCamera(Arena.PalmDrum);}
                    else
                    {
                        StartArena(name=="hand_block"?Arena.PalmBox:name=="hand_drum"?Arena.PalmDrum:Arena.Palm);
                        paused=true;Move(40);
                        if(name!="hand_ball")
                        {
                            SetFingerGoal(0,18);Move(65);
                            ResetView(31,true);view.pitch=16;view.distance=.083f;
                        }
                    }
                }
                else if(name=="roll"||name=="drum"||name=="impact"||name=="box")
                {
                    StartArena(name=="roll"?Arena.Roll:name=="drum"?Arena.Drum:name=="impact"?Arena.Impact:Arena.Box);
                    paused=true;Move(name=="impact"?36:name=="box"?5:45);
                }
                else if(name=="lift"||name=="wrap_lift")
                {
                    StartCarry(name=="wrap_lift");paused=true;Move(32);
                    CloseLoad();Move(80);HandTarget(Vector3.forward*.08f);Move(60);
                }
                else if(name=="carry"){HandTarget(new Vector3(0,.10f,.08f));Move(68);}
                else if(name=="let_go"){OpenLoad();Move(6);}
                else if(name=="landed")Move(50);
                else if(name=="sliding")
                {
                    HandTarget(new Vector3(0,.10f,.08f));Move(68);
                    setup.friction=.02f;Move(1);
                }
                else if(name=="dropped")Move(48);
                else Move(45);
                if(shown.version==4)Debug.Log("[R4] "+name+" "+JsonUtility.ToJson(shown.solid));
                if(shown.setup.movable)Debug.Log("[R3] "+name+" "+JsonUtility.ToJson(shown.motion));
                for(int k=0;k<8;k++)yield return null;
                yield return new WaitForEndOfFrame();
                // Keep the normal desktop screenshot path. A hidden DXGI
                // window may supply no backbuffer; render the scene camera.
                var image=ScreenCapture.CaptureScreenshotAsTexture();
                if(image.GetPixel(30,30).maxColorComponent<.01f&&image.GetPixel(image.width/2,image.height/2).maxColorComponent<.01f)
                {
                    Debug.Log("[Capture] offscreen camera "+name);
                    var prev=RenderTexture.active;
                    var rt=RenderTexture.GetTemporary(image.width,image.height,24);
                    try
                    {
                        cam.targetTexture=rt;cam.Render();
                        RenderTexture.active=rt;
                        image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);
                        image.Apply();
                        if(image.GetPixel(30,30).maxColorComponent<.01f)throw new InvalidDataException("Empty camera "+name);
                    }
                    finally{cam.targetTexture=null;RenderTexture.active=prev;RenderTexture.ReleaseTemporary(rt);}
                }
                File.WriteAllBytes(Path.Combine(path,name+".png"),image.EncodeToPNG());
                Debug.Log("[G2] "+name+" "+image.width+"x"+image.height+" gap="+fk.Gap+" bilateral="+shown.feedback.bilateral+" tripod="+shown.feedback.tripod+" wrap="+shown.feedback.wrapContact);
                Destroy(image);
            }
            Application.Quit();
        }
    }
}
