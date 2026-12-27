using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
#if UNITY_EDITOR
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
#endif

namespace Neuralife.Validation
{
    // Also compiled by the .NET probe outside Unity. Commands in SI units.
    internal static class PinchDrive
    {
        public const string Digest = "dbf862e5147e1fc70b972038db565eaebea253cc4eacab8785f5e13b4f2b600d";
        public const int Count = 1200;

        public struct Frame
        {
            public double Time, Outward, Up;
        }

        public static Frame[] Read(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
                if (!string.Equals(Digest, actual, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose the unmodified pinch-drive.csv from lab.py.");
            }
            // The digest fixes the header, line endings, row count and complete profile.
            var lines = Encoding.ASCII.GetString(bytes).Split('\n');
            var frames = new Frame[Count];
            for (int i = 0; i < Count; i++)
            {
                var fields = lines[i + 1].Split(',');
                frames[i] = new Frame {
                    Time = int.Parse(fields[0], CultureInfo.InvariantCulture) / 1e6,
                    Outward = int.Parse(fields[1], CultureInfo.InvariantCulture) / 1e9,
                    Up = int.Parse(fields[2], CultureInfo.InvariantCulture) / 1e9
                };
            }
            return frames;
        }

        // Unity x/right, y/up, z/depth to the exported x/right, y/depth, z/up convention.
        public static float[] Canonical(float x, float y, float z) => new[] { x, z, y };

        // Contacts can appear in either body order, or multiple times on one pad.
        public static int IdentifyPad(int first, int second, int target, int left, int right)
        {
            int id = first == target ? second : second == target ? first : 0;
            return id == left ? 1 : id == right ? 2 : 0;
        }
    }

#if UNITY_EDITOR
    // Editor-only. The simulation runs synchronously in separate local physics scenes.
    // No changes to gravity, time settings, active scene or controller inputs.
    public static class NeuralifePinchValidation
    {
        const string Menu = "Neuralife/Biomechanics/Export pinch comparison (Play Mode)";
        const double Gravity = 9.80665;
        const double Step = .001;
        const float Radius = .03f, HalfHeight = .05f;

        [Serializable] sealed class Geometry
        {
            public string schema = "pinch/1", frame = "pad-outward-lift-up";
            public double cylinder_radius_m = .03, cylinder_height_m = .10, mass_kg = .035;
            public double[] pad_halfsize_m = { .007, .014, .019 };
            public double step_s = Step, gravity_m_s2 = Gravity, lift_start_s = .3, release_s = .85;
        }

        [Serializable] struct Sample
        {
            public double t_s, x_cmd_m, z_cmd_m;
            public float lift_m, pad_lift_m;
            public int pad_count, overlap_pad_count;
        }

        [Serializable] sealed class Trial
        {
            public double friction;
            public Sample[] samples = new Sample[PinchDrive.Count];
            public List<Contact> contacts = new List<Contact>();
        }

        [Serializable] sealed class Export
        {
            public string engine = "Unity", version = Application.unityVersion;
            public string pad_observation = "Physics.ContactEvent";
            public string drive_sha256 = PinchDrive.Digest;
            public Geometry scene = new Geometry();
            public Trial[] pinch = new Trial[3];
        }

        [MenuItem(Menu, true)]
        static bool Ready() => EditorApplication.isPlaying && !EditorApplication.isCompiling;

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!Ready()) throw new InvalidOperationException("Use Play Mode.");
            if (Physics.GetIgnoreLayerCollision(0, 0))
                throw new InvalidOperationException("Default-layer collisions disabled. No settings changed.");
            string input = EditorUtility.OpenFilePanel("Select pinch-drive.csv from lab.py", "", "csv");
            if (string.IsNullOrEmpty(input)) return;
            if (new FileInfo(input).Length > 65536) throw new InvalidDataException("Unexpected drive size.");
            var drive = PinchDrive.Read(File.ReadAllBytes(input));
            string file = EditorUtility.SaveFilePanel("New Unity pinch trace", "",
                "pinch-unity-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"), "json");
            if (string.IsNullOrEmpty(file)) return;
            string assets = Path.GetFullPath(Application.dataPath) + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(file).StartsWith(assets, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a destination outside Assets.");
            if (File.Exists(file)) throw new IOException("Choose a new file. Previous data was preserved.");

            var data = new Export();
            double[] values = { .1, .4, .8 };
            for (int i = 0; i < values.Length; ++i) data.pinch[i] = Simulate(values[i], drive);
            string json = JsonUtility.ToJson(data);
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(json);
            Debug.Log("Pinch comparison written to " + file);
        }

        [Serializable] sealed class Contact
        {
            public double t_s;
            public int pad;
            public float[] xyz_m, normal_to_object;
            public float distance_m;
        }

        // Copy the values in the callback. No native arrays survive the physics step.
        sealed class StepContacts
        {
            readonly int left, right, target, floor;
            readonly PhysicsScene world;
            readonly List<Contact> trace;
            public int Tick, Mask;
            public Vector3 Center;
            public bool SeenFloor;
            public Exception Failure;

            public StepContacts(PhysicsScene world, Collider[] pads, Collider cylinder,
                Collider floor, List<Contact> trace)
            {
                this.world = world;
                this.trace = trace;
                left = pads[0].GetInstanceID();
                right = pads[1].GetInstanceID();
                target = cylinder.GetInstanceID();
                this.floor = floor.GetInstanceID();
            }

            public void Collect(PhysicsScene scene, NativeArray<ContactPairHeader>.ReadOnly headers)
            {
                if (!world.Equals(scene)) return;
                // Unity catches and logs callback failures. Surface them to the export as well.
                try
                {
                    for (int h = 0; h < headers.Length; h++)
                    {
                        var header = headers[h];
                        for (int j = 0; j < header.PairCount; j++)
                        {
                            ref readonly var pair = ref header.GetContactPair(j);
                            if (pair.ContactCount == 0 || pair.IsCollisionExit) continue;
                            int a = pair.ColliderInstanceID, b = pair.OtherColliderInstanceID;
                            if ((a == floor && b == target) || (a == target && b == floor))
                                SeenFloor = true;
                            int pad = PinchDrive.IdentifyPad(a, b, target, left, right);
                            if (pad == 0) continue;
                            Mask |= pad;
                            if (Tick % 20 != 0) continue;
                            for (int p = 0; p < pair.ContactCount; p++)
                            {
                                ref readonly var point = ref pair.GetContactPoint(p);
                                var pos = point.Position;
                                var normal = point.Normal;
                                if (Vector3.Dot(normal, Center - pos) < 0) normal = -normal;
                                trace.Add(new Contact {
                                    t_s = Tick * Step, pad = pad, distance_m = point.Separation,
                                    xyz_m = PinchDrive.Canonical(pos.x, pos.y, pos.z),
                                    normal_to_object = PinchDrive.Canonical(normal.x, normal.y, normal.z)
                                });
                            }
                        }
                    }
                }
                catch (Exception e) { Failure = e; }
            }
        }

        static GameObject NewPart(Scene scene, string label, Vector3 position)
        {
            var obj = new GameObject(label);
            SceneManager.MoveGameObjectToScene(obj, scene);
            obj.transform.position = position;
            return obj;
        }

        static Rigidbody Body(Collider shape, PhysicMaterial material, float mass)
        {
            shape.sharedMaterial = material;
            shape.contactOffset = .00005f;
            var body = shape.gameObject.AddComponent<Rigidbody>();
            body.mass = mass;
            body.useGravity = false;
            body.sleepThreshold = body.drag = body.angularDrag = 0;
            body.solverIterations = 16;
            body.solverVelocityIterations = 6;
            return body;
        }

        // Unity has no analytic cylinder collider. A capsule introduces rounded end caps.
        static Mesh Cylinder()
        {
            const int n = 48;
            var v = new Vector3[2 * n + 2];
            var triangles = new int[12 * n];
            v[2 * n] = Vector3.down * HalfHeight;
            v[2 * n + 1] = Vector3.up * HalfHeight;
            for (int i = 0; i < n; ++i)
            {
                float a = 2 * Mathf.PI * i / n;
                var p = new Vector3(Radius * Mathf.Cos(a), 0, Radius * Mathf.Sin(a));
                v[i] = p + v[2 * n];
                v[n + i] = p + v[2 * n + 1];
                int j = (i + 1) % n;
                int[] faces = {i, n+i, j, j, n+i, n+j, 2*n, i, j, 2*n+1, n+j, n+i};
                Array.Copy(faces, 0, triangles, 12 * i, 12);
            }
            return new Mesh { name = "Pinch cylinder", vertices = v, triangles = triangles };
        }

        static Trial Simulate(double mu, PinchDrive.Frame[] drive)
        {
            var trial = new Trial { friction = mu };
            var scene = SceneManager.CreateScene("Pinch_" + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            StepContacts recorder = null;
            Mesh mesh = null;
            PhysicMaterial mat = null;
            try
            {
                var world = scene.GetPhysicsScene();
                if (!world.IsValid() || world == Physics.defaultPhysicsScene)
                    throw new InvalidOperationException("Isolated physics scene required.");
                mat = new PhysicMaterial("Pinch test") { dynamicFriction = (float)mu,
                    staticFriction = (float)mu, bounciness = 0, frictionCombine = PhysicMaterialCombine.Average };
                var floor = NewPart(scene, "Floor", Vector3.down * .01f).AddComponent<BoxCollider>();
                floor.size = new Vector3(.4f, .02f, .4f);
                floor.contactOffset = .00005f;
                floor.sharedMaterial = mat;

                mesh = Cylinder();
                var cylinder = NewPart(scene, "Cylinder", Vector3.up * HalfHeight).AddComponent<MeshCollider>();
                cylinder.convex = true;
                cylinder.sharedMesh = mesh;
                cylinder.providesContacts = true;
                Rigidbody target = Body(cylinder, mat, .035f);
                target.centerOfMass = Vector3.zero;
                float transverse = target.mass * (3 * Radius * Radius + 4 * HalfHeight * HalfHeight) / 12;
                target.inertiaTensorRotation = Quaternion.identity;
                target.inertiaTensor = new Vector3(transverse, .5f * target.mass * Radius * Radius, transverse);

                var pads = new Rigidbody[2];
                var boxes = new BoxCollider[2];
                for (int k = 0; k < 2; ++k)
                {
                    var start = new Vector3((2*k-1)*.04f, HalfHeight, 0);
                    boxes[k] = NewPart(scene, "Pad" + k, start).AddComponent<BoxCollider>();
                    boxes[k].size = new Vector3(.014f, .038f, .028f);
                    pads[k] = Body(boxes[k], mat, .04f);
                    pads[k].constraints = RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotation;
                }

                recorder = new StepContacts(world, boxes, cylinder, floor, trial.contacts);
                Physics.ContactEvent += recorder.Collect;
                for (int i = 0; i < trial.samples.Length; ++i)
                {
                    double t = drive[i].Time, x = drive[i].Outward, z = drive[i].Up;
                    recorder.Tick = i;
                    recorder.Mask = 0;
                    recorder.Center = target.position;
                    var sample = new Sample { t_s = t, x_cmd_m = x, z_cmd_m = z,
                        lift_m = target.position.y - HalfHeight,
                        pad_lift_m = (pads[0].position.y + pads[1].position.y) * .5f - HalfHeight };
                    for (int k = 0; k < 2; ++k)
                    {
                        var pad = pads[k];
                        if (Physics.ComputePenetration(boxes[k], pad.position, pad.rotation,
                            cylinder, target.position, target.rotation, out _, out _)) ++sample.overlap_pad_count;
                        var goal = new Vector3((2*k-1)*(.04f + (float)x), HalfHeight + (float)z, 0);
                        // 10 N s/m servo damping and 1 N s/m slide damping. Gravity is cancelled for pads.
                        pad.AddForce(950f * (goal - pad.position) - 11f * pad.velocity, ForceMode.Force);
                    }
                    target.AddForce(Vector3.down * (float)Gravity, ForceMode.Acceleration);
                    world.Simulate((float)Step);
                    if (recorder.Failure != null) throw new InvalidOperationException(
                        "Pinch contact stream failed.", recorder.Failure);
                    sample.pad_count = recorder.Mask == 3 ? 2 : recorder.Mask == 0 ? 0 : 1;
                    trial.samples[i] = sample;
                }
                if (!recorder.SeenFloor)
                    throw new InvalidOperationException("Missing cylinder-floor contact signal. Export cancelled.");
                return trial;
            }
            finally
            {
                if (recorder != null) Physics.ContactEvent -= recorder.Collect;
                if (scene.IsValid() && scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
                if (mesh) UnityEngine.Object.Destroy(mesh);
                if (mat) UnityEngine.Object.Destroy(mat);
            }
        }
    }
#endif
}
