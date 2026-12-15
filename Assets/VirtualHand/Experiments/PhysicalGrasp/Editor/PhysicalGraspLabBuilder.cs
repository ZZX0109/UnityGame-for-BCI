using System;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Authors the R19 physics lab on top of the R18 production-chain graph.
    /// It deliberately calls ContactGraspLabBuilder instead of copying a Host,
    /// router, Elena sampler, contact FSM, coordinator or command mapper.
    /// </summary>
    public static class PhysicalGraspLabBuilder
    {
        public const string Directory = "Assets/VirtualHand/Experiments/PhysicalGrasp";
        public const string ScenePath = Directory + "/PhysicalGraspLab.unity";
        public const string TracePath = Directory + "/PhysicalGraspTrace.ndjson";
        public const string PalmTracePath = Directory + "/PhysicalGraspPalmObservations.ndjson";

        static readonly float[] MassesKg = { 0.18f, 0.32f, 0.24f };

        [MenuItem("Neuralife/Virtual Hand/Build R19 Physical Grasp Lab")]
        public static void BuildScene()
        {
            EnsureFolders();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "PhysicalGraspLab";

            ContactGraspLabBuilder.SceneContents contents =
                ContactGraspLabBuilder.CreateSceneContents(scene,
                    "R19_Astra_PhysicalGraspLab", TracePath, PalmTracePath,
                    previewOnlyMarkers: false);

            // The R18 driver remains the sole Host drain and command mapper.
            // Physical replay controls the wrist and targets without teleporting
            // a live Rigidbody to an inferred contact point.
            contents.Driver.autoRun = false;
            contents.Driver.repositionTargetsForReplay = false;
            contents.Driver.configureReplayHandPlacement = false;

            GameObject executorObject = new GameObject("AuthorizedPhysicalConstraintExecutor");
            executorObject.transform.SetParent(contents.Root.transform, false);
            var executor = executorObject.AddComponent<PhysicalGraspExecutor>();
            // The lab driver initializes the explicit three-body registry in
            // Start. Avoid an earlier scene-wide FindObjectsOfType registry.
            executor.initializeOnAwake = false;
            // PhysicalGraspLabDriver owns the deterministic fixed-step trace;
            // prevent the executor's ordinary standalone FixedUpdate from
            // sampling the same simulation step twice in this lab.
            executor.physicsStepInFixedUpdate = false;
            executor.throwOnSubmitRefusal = false;
            executor.objectPositionToleranceM = 0.002f;
            executor.objectRotationToleranceDeg = 2f;
            executor.maxRecordCount = 8192;
            contents.Driver.additionalPreviewCommandSink = executor;

            ConfigureTargetDimensionsForElena(contents.Samplers, contents.Targets);
            PhysicalGraspBody[] bodies = ConfigureBodies(contents.Targets);
            var goals = CreateGoals(contents.Root.transform, contents.Targets);
            CreatePhysicalEnvironment(contents.Root.transform);
            // r4 (2026-12-11 spec): the two player-facing in-hand training
            // bodies - a large-pip die and a pen with two grip bands
            var die = CreateDie(contents.Root.transform, 0.05f);
            var pen = CreatePen(contents.Root.transform, 0.16f);
            CreateConstraintVisualization(contents.Root.transform, contents.Targets);

            GameObject driverObject = new GameObject("PhysicalGraspLabDriver");
            driverObject.transform.SetParent(contents.Root.transform, false);
            var physicalDriver = driverObject.AddComponent<PhysicalGraspLabDriver>();
            driverObject.AddComponent<EegHandPlayback>().enabled = false;
            driverObject.AddComponent<PhysicalGraspGaze>();
            physicalDriver.experimentCamera = contents.Root.GetComponentInChildren<Camera>();
            physicalDriver.dropCatcherRenderer = contents.Root.transform.Find("PhysicalEnvironment/DropCatcher")
                .GetComponent<Renderer>();
            var wiring = new SerializedObject(physicalDriver);
            wiring.FindProperty("manualArmsPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbBareArmLabRig.prefab");
            wiring.FindProperty("practiceTable").objectReferenceValue = contents.Root.GetComponentsInChildren<Collider>()
                .First(c => c.name == "StaticTable");
            wiring.FindProperty("acceptanceEntry").boolValue = true;
            wiring.ApplyModifiedPropertiesWithoutUndo();
            physicalDriver.contactDriver = contents.Driver;
            physicalDriver.executor = executor;
            physicalDriver.physicalBodies = bodies;
            physicalDriver.targets = contents.Targets;
            physicalDriver.goalZones = goals;
            physicalDriver.autoRun = true;
            physicalDriver.autoStepIntervalS = 0.12f;
            physicalDriver.exportRelativePath = TracePath;
            physicalDriver.replaySourceStepS = 1f / 60f;
            physicalDriver.resetSettleDelayS = 0.05f;
            physicalDriver.statusText = CreateStatusText(contents.Root.transform);
            BilateralSceneWiring.Bind(physicalDriver);
            CreateOperatorRuntime(contents.Root.transform, physicalDriver,
                die, pen);

            AddContractMarkers(contents.Root.transform);
            ValidateAuthoredScene(contents, executor, physicalDriver, bodies, goals);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[R19] Built " + ScenePath);
        }

        public static void BuildSceneFromCommandLine() => BuildScene();

        static PhysicalGraspBody[] ConfigureBodies(GraspGeometryTarget[] targets)
        {
            if (targets == null || targets.Length != 3)
                throw new InvalidOperationException("R19 requires the three R18 geometry targets.");

            GraspGeometryTarget[] ordered = targets.OrderBy(value => value.objectId).ToArray();
            float boxHalfX = ordered.Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Box).DimensionsM.x * 0.5f;
            float sphereHalfX = ordered.Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Sphere).DimensionsM.x * 0.5f;
            float cylinderHalfX = ordered.Single(value =>
                value.shape == GraspGeometryTarget.SurfaceShape.Cylinder).DimensionsM.x * 0.5f;
            var bodies = new PhysicalGraspBody[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                GraspGeometryTarget target = ordered[i];
                float x = target.shape == GraspGeometryTarget.SurfaceShape.Sphere
                    ? -(boxHalfX + sphereHalfX + 0.12f)
                    : target.shape == GraspGeometryTarget.SurfaceShape.Cylinder
                        ? boxHalfX + cylinderHalfX + 0.12f
                        : 0f;
                target.transform.SetPositionAndRotation(
                    new Vector3(x, target.DimensionsM.y * 0.5f + 0.001f, 0f),
                    Quaternion.identity);

                Rigidbody body = target.GetComponent<Rigidbody>();
                if (body == null)
                    body = target.gameObject.AddComponent<Rigidbody>();
                body.mass = MassesKg[i];
                body.useGravity = true;
                body.isKinematic = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.solverIterations = 12;
                body.solverVelocityIterations = 8;
                body.maxAngularVelocity = 35f;

                Collider[] colliders = target.GetComponentsInChildren<Collider>(true)
                    .Where(value => value != null && !value.isTrigger).ToArray();
                if (colliders.Length == 0)
                    throw new InvalidOperationException(target.targetId + " has no physical collider.");

                var profile = target.GetComponent<PhysicalGraspBody>();
                if (profile == null)
                    profile = target.gameObject.AddComponent<PhysicalGraspBody>();
                profile.objectId = target.objectId;
                profile.body = body;
                profile.colliders = colliders;
                profile.massKg = MassesKg[i];
                profile.staticFriction = i == 0 ? 0.55f : 0.70f;
                profile.dynamicFriction = i == 0 ? 0.42f : 0.58f;
                profile.linearSpring = 850f;
                profile.linearDamper = 58f;
                profile.angularSpring = 95f;
                profile.angularDamper = 12f;
                profile.maxForceN = 32f;
                profile.maxTorqueNm = 4.5f;
                profile.maxSlipM = 0.14f;
                profile.solverIterations = 12;
                profile.solverVelocityIterations = 8;
                profile.ApplyProfile();
                bodies[i] = profile;
            }
            return bodies;
        }


        /// <summary>
        /// r4 (2026-12-11 spec): builds the large-pip die - a 5 cm cube
        /// with high-contrast pip clusters on the faces used by the
        /// flip training (2 on +X face, 3 on +Z face, 5 on +Y). The
        /// pips are dark sphere studs so the "which face is up" read
        /// is unambiguous on camera and on device.
        /// </summary>
        static PhysicalGraspBody CreateDie(Transform parent, float sizeM)
        {
            GameObject die = GameObject.CreatePrimitive(PrimitiveType.Cube);
            die.name = "InHand_Die";
            die.transform.SetParent(parent, false);
            // Keep these optional props on the table, clear of the replay box at the origin.
            die.transform.position = new Vector3(-.28f, sizeM*.5f+.003f, -.27f);
            die.transform.localScale = new Vector3(sizeM, sizeM, sizeM);
            var renderer = die.GetComponent<Renderer>();
            renderer.sharedMaterial = CreateMaterial("R19_DieMaterial",
                new Color(0.92f, 0.90f, 0.82f));
            Rigidbody body = die.AddComponent<Rigidbody>();
            body.mass = 0.05f;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode =
                CollisionDetectionMode.ContinuousDynamic;

            Color pipColor = new Color(0.05f, 0.05f, 0.08f);
            CreatePipCluster(die.transform, Vector3.right, 2, sizeM,
                pipColor);
            CreatePipCluster(die.transform, Vector3.forward, 3, sizeM,
                pipColor);
            CreatePipCluster(die.transform, Vector3.up, 5, sizeM,
                pipColor);

            var profile = die.AddComponent<PhysicalGraspBody>();
            profile.objectId = 11;
            profile.body = body;
            profile.colliders = die.GetComponentsInChildren<Collider>()
                .Where(value => value != null && !value.isTrigger).ToArray();
            var graspTarget = die.AddComponent<GraspGeometryTarget>();
            graspTarget.objectId = profile.objectId;
            graspTarget.targetId = "inhand_die";
            graspTarget.shape = GraspGeometryTarget.SurfaceShape.Box;
            graspTarget.boxSizeM = new Vector3(sizeM, sizeM, sizeM);
            return profile;
        }

        static void CreatePipCluster(Transform die, Vector3 faceNormal,
            int pipCount, float sizeM, Color pipColor)
        {
            Material pipMaterial =
                CreateMaterial("R19_PipMaterial_" +
                               faceNormal.x.ToString("0") + "_" +
                               faceNormal.z.ToString("0"), pipColor);
            float face = sizeM * 0.5f;
            float pipRadius = sizeM * 0.07f;
            var offsets = PipOffsets(pipCount, sizeM * 0.5f);
            foreach (Vector2 offset in offsets)
            {
                GameObject pip = GameObject.CreatePrimitive(
                    PrimitiveType.Sphere);
                pip.name = "Pip";
                pip.transform.SetParent(die.transform, false);
                Vector3 local = faceNormal * (face + pipRadius * 0.2f);
                Vector3 side = faceNormal == Vector3.right ||
                               faceNormal == Vector3.left
                    ? Vector3.forward
                    : Vector3.right;
                pip.transform.localPosition = local +
                    side * offset.x + Vector3.up * offset.y;
                pip.transform.localScale = new Vector3(pipRadius * 2f,
                    pipRadius * 2f, pipRadius * 2f);
                pip.GetComponent<Renderer>().sharedMaterial = pipMaterial;
            }
        }

        static Vector2[] PipOffsets(int pipCount, float halfExtent)
        {
            float spread = halfExtent * 0.5f;
            switch (pipCount)
            {
                case 2:
                    return new[]
                    {
                        new Vector2(-spread, spread * 0.6f),
                        new Vector2(spread, -spread * 0.6f),
                    };
                case 3:
                    return new[]
                    {
                        new Vector2(-spread, spread),
                        new Vector2(0f, 0f),
                        new Vector2(spread, -spread),
                    };
                case 5:
                    return new[]
                    {
                        new Vector2(-spread, spread),
                        new Vector2(spread, spread),
                        new Vector2(0f, 0f),
                        new Vector2(-spread, -spread),
                        new Vector2(spread, -spread),
                    };
                default:
                    return new[] { Vector2.zero };
            }
        }

        /// <summary>
        /// r4 (2026-12-11 spec): builds the grip-training pen - a thin
        /// cylinder with two contrasting grip bands. The bands are the
        /// visible markers the operator shifts between; success reads
        /// the pen displacement relative to the palm across the band
        /// separation.
        /// </summary>
        static PhysicalGraspBody CreatePen(Transform parent, float lengthM)
        {
            GameObject pen = GameObject.CreatePrimitive(
                PrimitiveType.Cylinder);
            pen.name = "InHand_Pen";
            pen.transform.SetParent(parent, false);
            pen.transform.position = new Vector3(.28f, lengthM*.5f+.005f, .405f);
            // Unity cylinder axis is Y; lay the pen along X for a
            // natural pencil grip
            pen.transform.localScale = new Vector3(lengthM, 0.004f, 0.004f);
            pen.transform.rotation = Quaternion.Euler(0f, 0f, -90f);
            pen.GetComponent<Renderer>().sharedMaterial =
                CreateMaterial("R19_PenMaterial",
                    new Color(0.85f, 0.30f, 0.20f));
            Rigidbody body = pen.AddComponent<Rigidbody>();
            body.mass = 0.02f;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode =
                CollisionDetectionMode.ContinuousDynamic;

            Material bandMaterial = CreateMaterial("R19_PenBandMaterial",
                new Color(0.95f, 0.85f, 0.15f));
            float halfLength = lengthM * 0.5f;
            for (int band = 0; band < 2; band++)
            {
                GameObject ring = GameObject.CreatePrimitive(
                    PrimitiveType.Cylinder);
                ring.name = "GripBand" + band;
                ring.transform.SetParent(pen.transform, false);
                float x = halfLength * (band == 0 ? -0.30f : 0.30f);
                ring.transform.localPosition = new Vector3(x, 0f, 0f);
                ring.transform.localScale = new Vector3(0.06f, 0.12f, 0.06f);
                ring.transform.rotation = Quaternion.identity;
                ring.GetComponent<Renderer>().sharedMaterial =
                    bandMaterial;
            }

            var profile = pen.AddComponent<PhysicalGraspBody>();
            profile.objectId = 12;
            profile.body = body;
            profile.colliders = pen.GetComponentsInChildren<Collider>()
                .Where(value => value != null && !value.isTrigger).ToArray();
            var graspTarget = pen.AddComponent<GraspGeometryTarget>();
            graspTarget.objectId = profile.objectId;
            graspTarget.targetId = "inhand_pen";
            graspTarget.shape = GraspGeometryTarget.SurfaceShape.Cylinder;
            graspTarget.cylinderRadiusM = 0.004f;
            graspTarget.cylinderHeightM = lengthM;
            return profile;
        }

        /// <summary>
        /// r4: attaches the real-time operator runtime to the lab root
        /// and wires the accepted chain references plus the two
        /// training bodies.
        /// </summary>
        static void CreateOperatorRuntime(Transform root,
            PhysicalGraspLabDriver physicalDriver, PhysicalGraspBody die,
            PhysicalGraspBody pen)
        {
            GameObject operatorObject = new GameObject(
                "InHandOperatorRuntime");
            operatorObject.transform.SetParent(root.transform, false);
            var runtime =
                operatorObject.AddComponent<InHandOperatorRuntime>();
            runtime.physicalLab = physicalDriver;
            runtime.contactDriver = physicalDriver.contactDriver;
            runtime.executor = physicalDriver.executor;
            runtime.die = die;
            runtime.pen = pen;
        }

        static PhysicalGraspGoalBinding[] CreateGoals(Transform parent,
            GraspGeometryTarget[] targets)
        {
            var root = new GameObject("PhysicalPlacementGoals");
            root.transform.SetParent(parent, false);
            Material material = CreateMaterial("R19_GoalMaterial",
                new Color(0.25f, 1f, 0.55f, 0.22f));
            var ordered = targets.OrderBy(value => value.objectId).ToArray();
            var result = new PhysicalGraspGoalBinding[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                GraspGeometryTarget target = ordered[i];
                GameObject goal = GameObject.CreatePrimitive(PrimitiveType.Cube);
                goal.name = "Goal_" + target.objectId + "_" + target.shape;
                goal.transform.SetParent(root.transform, false);
                goal.transform.position = new Vector3(target.transform.position.x,
                    target.transform.position.y,
                    target.DimensionsM.z * 0.5f + 0.05f);
                goal.transform.localScale = target.DimensionsM + new Vector3(0.035f, 0.025f, 0.035f);
                goal.GetComponent<Renderer>().sharedMaterial = material;
                Collider collider = goal.GetComponent<Collider>();
                collider.isTrigger = true;
                result[i] = new PhysicalGraspGoalBinding
                {
                    objectId = target.objectId,
                    goalZone = collider,
                };
            }
            return result;
        }

        /// <summary>
        /// The replay uses the real Elena tip Transforms. Size the three
        /// physical surfaces once at authoring time so every finger in a power
        /// pattern can cross the frozen -5 mm contact threshold after a rigid
        /// wrist translation. Runtime never resizes or teleports a target.
        /// </summary>
        static void ConfigureTargetDimensionsForElena(ElenaSkinContactSampler[] samplers,
            GraspGeometryTarget[] targets)
        {
            Vector3 maxHalf = Vector3.zero;
            float maxRadius = 0f;
            float maxRadial = 0f;
            foreach (ElenaSkinContactSampler sampler in samplers)
            {
                var points = new Vector3[5];
                Bounds bounds = default;
                Vector3 centroid = Vector3.zero;
                for (int finger = 0; finger < points.Length; finger++)
                {
                    if (!sampler.TryGetTipTransform((FingerContactFinger)finger,
                            out Transform tip, out string reason))
                        throw new InvalidOperationException("missing Elena tip: " + reason);
                    points[finger] = tip.position;
                    centroid += points[finger];
                    if (finger == 0)
                        bounds = new Bounds(points[finger], Vector3.zero);
                    else
                        bounds.Encapsulate(points[finger]);
                }
                centroid /= points.Length;
                foreach (Vector3 point in points)
                {
                    Vector3 offset = point - centroid;
                    maxHalf = Vector3.Max(maxHalf,
                        new Vector3(Mathf.Abs(offset.x), Mathf.Abs(offset.y),
                            Mathf.Abs(offset.z)));
                    maxRadius = Mathf.Max(maxRadius, offset.magnitude);
                    maxRadial = Mathf.Max(maxRadial,
                        Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z));
                    // Runtime replay aligns the selected tips by their minimax
                    // bounds center.  Cylinder sizing must cover both that
                    // center and the arithmetic-center envelope used by the
                    // already validated sphere/box authoring path.
                    Vector3 boundsOffset = point - bounds.center;
                    maxRadial = Mathf.Max(maxRadial,
                        Mathf.Sqrt(boundsOffset.x * boundsOffset.x +
                                   boundsOffset.z * boundsOffset.z));
                }
            }

            // Margin is deliberately > the FSM's frozen 5 mm enter depth.
            // The tracked replay deforms the Elena finger spread relative to
            // the authored rest pose (especially the abducted thumb). Keep an
            // explicit 90 mm envelope so all five runtime skin tips remain at
            // least 5 mm inside during a power-wrap sample.
            const float contactMarginM = 0.090f;
            foreach (GraspGeometryTarget target in targets)
            {
                switch (target.shape)
                {
                    case GraspGeometryTarget.SurfaceShape.Sphere:
                        target.sphereRadiusM = Mathf.Max(0.06f,
                            maxRadius + contactMarginM);
                        target.sceneCollider.transform.localScale =
                            Vector3.one * (target.sphereRadiusM * 2f);
                        break;
                    case GraspGeometryTarget.SurfaceShape.Box:
                        const float boxEnterDepthM = 0.012f;
                        target.boxSizeM = Vector3.Max(new Vector3(0.08f, 0.08f, 0.08f),
                            (maxHalf + Vector3.one *
                                (contactMarginM + boxEnterDepthM)) * 2f);
                        target.sceneCollider.transform.localScale = target.boxSizeM;
                        break;
                    case GraspGeometryTarget.SurfaceShape.Cylinder:
                        // The frozen FSM enters at -5 mm.  Preserve an extra
                        // 8 mm radial/axial depth after the real Elena replay
                        // pose is routed through the production wrist chain.
                        const float cylinderEnterDepthM = 0.008f;
                        target.cylinderRadiusM = Mathf.Max(0.05f,
                            maxRadial + contactMarginM + cylinderEnterDepthM);
                        target.cylinderHeightM = Mathf.Max(0.10f,
                            (maxHalf.y + contactMarginM + cylinderEnterDepthM) * 2f);
                        target.sceneCollider.transform.localScale = new Vector3(
                            target.cylinderRadiusM * 2f,
                            target.cylinderHeightM * 0.5f,
                            target.cylinderRadiusM * 2f);
                        break;
                }
                if (!target.TryValidate(out string reason))
                    throw new InvalidOperationException(target.targetId + ":" + reason);
            }
        }

        static void CreatePhysicalEnvironment(Transform parent)
        {
            var root = new GameObject("PhysicalEnvironment");
            root.transform.SetParent(parent, false);
            Material tableMaterial = CreateMaterial("R19_TableMaterial",
                new Color(0.16f, 0.18f, 0.22f, 1f));

            GameObject table = GameObject.CreatePrimitive(PrimitiveType.Cube);
            table.name = "StaticTable";
            table.transform.SetParent(root.transform, false);
            table.transform.position = new Vector3(0f, -0.025f, 0.07f);
            table.transform.localScale = new Vector3(1.45f, 0.05f, 0.90f);
            table.GetComponent<Renderer>().sharedMaterial = tableMaterial;

            GameObject catcher = GameObject.CreatePrimitive(PrimitiveType.Cube);
            catcher.name = "DropCatcher";
            catcher.transform.SetParent(root.transform, false);
            catcher.transform.position = new Vector3(0f, -0.34f, 0.07f);
            catcher.transform.localScale = new Vector3(1.7f, 0.04f, 1.1f);
            catcher.GetComponent<Renderer>().sharedMaterial = tableMaterial;
        }

        static void CreateConstraintVisualization(Transform parent,
            GraspGeometryTarget[] targets)
        {
            var root = new GameObject("ConstraintAndTrajectoryVisualization");
            root.transform.SetParent(parent, false);
            Material lineMaterial = AssetDatabase.GetBuiltinExtraResource<Material>(
                "Default-Line.mat");
            foreach (GraspGeometryTarget target in targets.OrderBy(value => value.objectId))
            {
                var lineObject = new GameObject("ConstraintLine_Object_" + target.objectId);
                lineObject.transform.SetParent(root.transform, false);
                var line = lineObject.AddComponent<LineRenderer>();
                line.positionCount = 2;
                line.startWidth = line.endWidth = 0.002f;
                line.sharedMaterial = lineMaterial;
                line.enabled = false;
            }

            foreach (string axis in new[] { "PalmAxis_X", "PalmAxis_Y", "PalmAxis_Z" })
            {
                var marker = new GameObject(axis);
                marker.transform.SetParent(root.transform, false);
            }
        }

        static TextMesh CreateStatusText(Transform parent)
        {
            var textObject = new GameObject("PhysicalGraspStatus");
            textObject.transform.SetParent(parent, false);
            textObject.transform.position = new Vector3(-0.34f, 0.44f, 0.08f);
            var text = textObject.AddComponent<TextMesh>();
            text.characterSize = 0.011f;
            text.fontSize = 42;
            text.anchor = TextAnchor.UpperLeft;
            text.text = "R19 PhysicalGrasp starting";
            return text;
        }

        static Material CreateMaterial(string name, Color color)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
                throw new InvalidOperationException("Unity Standard shader is unavailable.");
            var material = new Material(shader) { name = name, color = color };
            if (color.a < 0.999f)
            {
                material.SetFloat("_Mode", 3f);
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.DisableKeyword("_ALPHATEST_ON");
                material.EnableKeyword("_ALPHABLEND_ON");
                material.renderQueue = 3000;
            }
            return material;
        }

        static void AddContractMarkers(Transform parent)
        {
            foreach (string name in new[]
            {
                "CONTRACT_ProductionHostAndCoordinatorRemainAuthority",
                "CONTRACT_MapperAuthorizedCommandsOnly",
                "CONTRACT_REPLAY_NotDeviceOrHumanMeasurement",
                "CONTRACT_NoHandParentingOrRuntimeTargetTeleport",
                "CONTRACT_OnePhysicalConstraintPerObject",
            })
            {
                var marker = new GameObject(name);
                marker.transform.SetParent(parent, false);
            }
        }

        static void ValidateAuthoredScene(ContactGraspLabBuilder.SceneContents contents,
            PhysicalGraspExecutor executor, PhysicalGraspLabDriver driver,
            PhysicalGraspBody[] bodies, PhysicalGraspGoalBinding[] goals)
        {
            if (contents.Host == null || contents.Router == null || contents.Provider == null ||
                contents.Samplers == null || contents.Samplers.Length != 2)
                throw new InvalidOperationException("R18 production-chain graph is incomplete.");
            if (executor == null || driver == null || bodies.Length != 3 || goals.Length != 3)
                throw new InvalidOperationException("R19 physics graph is incomplete.");
            if (UnityEngine.Object.FindObjectsOfType<Joint>(true).Length != 0)
                throw new InvalidOperationException("No Joint may exist before authorized Attach.");
            if (contents.Targets.Any(value => value.transform.parent == contents.Hands.transform ||
                                             value.transform.IsChildOf(contents.Hands.transform)))
                throw new InvalidOperationException("A physical object must never be parented to a hand.");
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments"))
                AssetDatabase.CreateFolder("Assets/VirtualHand", "Experiments");
            if (!AssetDatabase.IsValidFolder(Directory))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments", "PhysicalGrasp");
            if (!AssetDatabase.IsValidFolder(Directory + "/Editor"))
                AssetDatabase.CreateFolder(Directory, "Editor");
        }
    }
}
