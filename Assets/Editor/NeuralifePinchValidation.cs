using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.Validation
{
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
            public int pad_count;
        }

        [Serializable] sealed class Trial
        {
            public double friction;
            public Sample[] samples = new Sample[1200];
        }

        [Serializable] sealed class Export
        {
            public string engine = "Unity", version = Application.unityVersion;
            public string pad_observation = "pre-step convex overlap (ComputePenetration)";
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
            string file = EditorUtility.SaveFilePanel("New Unity pinch trace", "",
                "pinch-unity-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"), "json");
            if (string.IsNullOrEmpty(file)) return;
            if (File.Exists(file)) throw new IOException("Choose a new file. Previous data was preserved.");

            var data = new Export();
            double[] values = { .1, .4, .8 };
            for (int i = 0; i < values.Length; ++i) data.pinch[i] = Simulate(values[i]);
            string json = JsonUtility.ToJson(data);
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(json);
            Debug.Log("Pinch comparison written to " + file);
        }

        static double Ramp(double t, double start, double duration)
        {
            double u = Math.Max(0, Math.Min(1, (t - start) / duration));
            return .5 - .5 * Math.Cos(Math.PI * u);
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

        static Trial Simulate(double mu)
        {
            var trial = new Trial { friction = mu };
            var scene = SceneManager.CreateScene("Pinch_" + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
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

                for (int i = 0; i < trial.samples.Length; ++i)
                {
                    double t = i / 1000.0;
                    double x = -.004 * (Ramp(t, .05, .15) - Ramp(t, .85, .12));
                    double z = .035 * Ramp(t, .30, .30);
                    var sample = new Sample { t_s = t, x_cmd_m = x, z_cmd_m = z,
                        lift_m = target.position.y - HalfHeight,
                        pad_lift_m = (pads[0].position.y + pads[1].position.y) * .5f - HalfHeight };
                    for (int k = 0; k < 2; ++k)
                    {
                        var pad = pads[k];
                        if (Physics.ComputePenetration(boxes[k], pad.position, pad.rotation,
                            cylinder, target.position, target.rotation, out _, out _)) ++sample.pad_count;
                        var goal = new Vector3((2*k-1)*(.04f + (float)x), HalfHeight + (float)z, 0);
                        // 10 N s/m servo damping and 1 N s/m slide damping. Gravity is cancelled for pads.
                        pad.AddForce(950f * (goal - pad.position) - 11f * pad.velocity, ForceMode.Force);
                    }
                    trial.samples[i] = sample;
                    target.AddForce(Vector3.down * (float)Gravity, ForceMode.Acceleration);
                    world.Simulate((float)Step);
                }
                return trial;
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
                if (mesh) UnityEngine.Object.Destroy(mesh);
                if (mat) UnityEngine.Object.Destroy(mat);
            }
        }
    }
}
