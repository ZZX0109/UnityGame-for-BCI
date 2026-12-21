using System;
using System.IO;
using Neuralife.Sdk;
using UnityEngine;

namespace Neuralife.Samples
{
    public sealed class LocalReplayDemo : MonoBehaviour
    {
        public TextAsset recording;
        private readonly ILocalLab lab = new LocalLab();
        private LocalExchange exchange;
        public int EventCount { get; private set; }
        public string LastCommand { get; private set; }
        public string Error { get; private set; }
        public bool Finished => EventCount > 0 && !lab.ReadState().running;

        private void OnEnable()
        {
            if (Camera.main == null && GetComponent<Camera>() == null)
            {
                var camera = gameObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.035f,.07f,.12f);
            }
            lab.Received += OnFrame;
            PlayFixture();
        }

        private void OnFrame(Frame frame)
        {
            EventCount++;
            LastCommand = frame.command;
            Debug.Log("Neuralife SDK / " + frame.source + " / " + frame.seq + " / " + frame.command);
        }

        public void PlayFixture()
        {
            StopAll();
            LastCommand = null;
            EventCount = 0;
            Error = lab.Start("offline-example");
            if (Error == "") Error = lab.LoadReplay(recording ? recording.text : null, "right");
            if (Error != "") lab.Stop();
        }

        private void Update()
        {
            if (exchange != null)
            {
                if (exchange.Pump()) Error = exchange.Result.error;
            }
            else if (lab.ReadState().running) Error = lab.Advance();
        }

        public string ReceivePython(string parent)
        {
            StopAll();
            EventCount = 0;
            LastCommand = null;
            Error = "";
            exchange = new LocalExchange(parent);
            return exchange.DirectoryPath;
        }

        public ReplayResult Reply => exchange?.Result;

        private void StopAll()
        {
            exchange?.Dispose();
            exchange = null;
            lab.Stop();
        }

        private void OnDisable()
        {
            lab.Received -= OnFrame;
            StopAll();
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(24, 24, Mathf.Max(320, Screen.width - 48), Screen.height - 48), GUI.skin.box);
            GUILayout.Label("NEURALIFE    /    LOCAL SDK   " + Wire.Version);
            GUILayout.Label("Offline recording   •   Virtual hand only   •   No device output");
            var s = exchange == null ? lab.ReadState() : exchange.State;
            GUILayout.Label("Session   " + s.phase + "    |    Simulation   " +
                (s.simulatedClosed.HasValue ? (s.simulatedClosed.Value ? "closed" : "open") : "idle"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Replay sample")) PlayFixture();
            if (GUILayout.Button("Receive Python"))
            {
                ReceivePython(Path.Combine(Application.temporaryCachePath, "NeuralifeInbox"));
            }
            if (GUILayout.Button("Stop")) StopAll();
            GUILayout.EndHorizontal();
            if (exchange == null) GUILayout.Label("Events   " + EventCount + "    Last   " + LastCommand);
            else
            {
                GUILayout.Label(exchange.Result == null ? "Send within 30 seconds" :
                    "Received " + exchange.Result.events.Length + " events");
                GUILayout.TextField(exchange.DirectoryPath);
                if (GUILayout.Button("Copy folder")) GUIUtility.systemCopyBuffer = exchange.DirectoryPath;
            }
            if (!string.IsNullOrEmpty(Error)) GUILayout.Label("Error   " + Error);
            GUILayout.EndArea();
        }
    }
}
