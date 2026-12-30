using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    internal interface IDailyTask
    {
        void Build(DailyWorld w);
        TaskResult Tick(DailyWorld w, float dt);
    }

    [Serializable]
    internal struct TaskResult
    {
        public string phase, hint, metrics;
        public bool success;
        public TaskResult(string phase, string hint, string metrics, bool success = false)
        {
            this.phase = phase;
            this.hint = hint;
            this.metrics = metrics;
            this.success = success;
        }
    }

    internal sealed class DailyWorld
    {
        public Transform Root { get; }
        internal readonly Dictionary<int,Rigidbody> Bodies = new Dictionary<int,Rigidbody>();
        internal readonly List<Collider> Grips = new List<Collider>();
        internal readonly List<int> Ids = new List<int>();
        internal readonly bool[] Fine = new bool[3], ReleasedNormally = new bool[3], Tracking = new bool[2];
        internal PhysicalGraspExecutor Executor;
        internal readonly DailySurfaces Surfaces = new DailySurfaces();
        internal bool Tray, Knife, Vessels;
        internal Collider Table, Deck;
        public Vector3[] Tips { get; internal set; } = Array.Empty<Vector3>();
        public DailyWorld(Transform root) => Root = root;
        public bool Tracked(bool left) => Tracking[left ? 0 : 1];
        public bool Released(int id) => id>0 && id<ReleasedNormally.Length && ReleasedNormally[id] && !Held(id);
        public bool Held(int id) => Executor && Executor.TryGetBinding(id, out _);
        public bool Pinched(int id) => Executor && Executor.TryGetBinding(id, out var b) && b.Mode == GraspMode.Pinch;
        public bool BothHeld => Executor && Executor.TryGetBinding(1, out var a) &&
            Executor.TryGetBinding(2, out var b) && a.OwnerHand != b.OwnerHand;

        public Rigidbody Body(int id, string name, Vector3 localPosition, float kg)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(Root, false);
            obj.transform.localPosition = localPosition;
            var body = obj.AddComponent<Rigidbody>();
            body.mass = kg;
            body.solverIterations = 16;
            body.solverVelocityIterations = 6;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            Bodies.Add(id, body);
            return body;
        }

        public GameObject Part(Transform parent, PrimitiveType shape, string name, Vector3 localPosition,
                               Vector3 fullSize, Color color, bool solid = true)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            if (shape == PrimitiveType.Cylinder) fullSize.y *= .5f;
            go.transform.localScale = fullSize;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color", color);
            properties.SetColor("_BaseColor", color);
            go.GetComponent<Renderer>().SetPropertyBlock(properties);
            var collider = go.GetComponent<Collider>();
            if (!solid || shape == PrimitiveType.Cylinder)
            {
                // Unity's primitive cylinder comes with a rounded capsule, which tips over on a table.
                if (collider) UnityEngine.Object.DestroyImmediate(collider);
                if (solid)
                {
                    var mesh = go.AddComponent<MeshCollider>();
                    mesh.convex = true;
                    mesh.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
                    collider = mesh;
                }
            }
            if (collider) collider.contactOffset = .0008f;
            return go;
        }

        public void Grip(int id, Collider collider, bool fine = false)
        {
            if (id < 1 || id > 2 || !collider || collider.attachedRigidbody != Bodies[id] ||
                collider.isTrigger || !collider.enabled || Grips.Contains(collider))
                throw new ArgumentException("Invalid grip surface for object " + id);
            Fine[id] |= fine;
            Grips.Add(collider);
            Ids.Add(id);
        }

        internal bool FirmVessels { get; private set; }
        internal bool PreserveReleasePose { get; private set; }
        internal bool ProtectPalm { get; private set; }
        internal const float CylinderSpring=14000f;
        internal static bool UseVesselOption(bool vessels,bool guarded,bool requested,int practiceMs) =>
            vessels && guarded && requested && DailyGripGuard.Window(practiceMs)>0;
        internal static bool UseFirmDrive(bool vessels,bool guarded,bool requested,int practiceMs) =>
            UseVesselOption(vessels,guarded,requested,practiceMs);

        internal void BindPhysics(bool guardVesselBase=false,bool firmRequested=false,int practiceMs=0,
            bool releaseRequested=false,bool palmRequested=false,bool allowAssessmentDisplay=false)
        {
            FirmVessels=UseFirmDrive(Vessels,guardVesselBase,firmRequested,practiceMs);
            PreserveReleasePose=UseVesselOption(Vessels,guardVesselBase,releaseRequested,practiceMs);
            // This is a post-sampling skin correction, independent of grip
            // recovery. Never enable practice springs or release aids with it.
            ProtectPalm=Vessels && guardVesselBase && palmRequested &&
                (allowAssessmentDisplay || DailyGripGuard.Window(practiceMs)>0);
            Surfaces.Build(this);
            var profiles = new PhysicalGraspBody[2];
            for (int id = 1; id <= 2; ++id)
            {
                if (!Ids.Contains(id)) throw new InvalidOperationException("Missing grip " + id);
                var rb = Bodies[id];
                var p = profiles[id-1] = rb.gameObject.AddComponent<PhysicalGraspBody>();
                p.objectId = id;
                p.body = rb;
                p.massKg = rb.mass;
                p.colliders = rb.GetComponentsInChildren<Collider>();
                // The thin convex mesh base can cross the tabletop in one
                // physics step. Preserve its speculative contacts after release.
                p.UseSpeculativeCcd = guardVesselBase && Vessels;
                p.PreserveReleasePose=PreserveReleasePose;
                // Match the bilateral cylinder's compliance for an opt-in practice
                // comparison. Retain gravity, wrist targets, force caps and slip limits.
                if(FirmVessels)p.linearSpring=CylinderSpring;
                p.solverIterations = rb.solverIterations;
                p.solverVelocityIterations = rb.solverVelocityIterations;
                // The handles are welded to a single deck. Opposing wrist rolls
                // must not apply two conflicting rigid orientation targets.
                if (Tray)
                {
                    p.angularSpring = 1.2f;
                    p.angularDamper = .12f;
                    p.maxTorqueNm = .55f;
                    p.linearSpring = 1800f;
                }
                p.linearDamper = 2 * Mathf.Sqrt(p.linearSpring * rb.mass);
            }
            var rig = new GameObject("Local grasp constraints");
            rig.transform.SetParent(Root,false);
            rig.SetActive(false);
            Executor = rig.AddComponent<PhysicalGraspExecutor>();
            Executor.initializeOnAwake = false;
            Executor.physicsStepInFixedUpdate = false;
            rig.SetActive(true);
            Executor.Initialize(profiles);
        }
    }
}
