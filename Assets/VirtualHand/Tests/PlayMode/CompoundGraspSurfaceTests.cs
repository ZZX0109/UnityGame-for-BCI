// GLM-H09-112: acceptance tests for the compound grasp surface — part
// registration integrity, nearest-part projection with world point/normal,
// object-id vs part-id distinction, versioned export ordering, spec edge
// cases (equal-distance tie break, nonfinite refusal, disabled parts,
// rotated/scaled roots, part-order changes), and the saved CompoundObjectLab
// integration: two objects never merge and the accepted GeometricGraspPolicy
// receives candidate-only observations. No grasp ownership is granted here.
using System;
using System.Collections;
using System.IO;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.Tests
{
    public class CompoundGraspSurfaceTests
    {
        GameObject _root;
        CompoundGraspSurface _surface;

        Collider MakePart(string name, Vector3 position,
            PrimitiveType type = PrimitiveType.Cube)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(_root.transform, false);
            go.transform.position = position;
            return go.GetComponent<Collider>();
        }

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("compound-surface");
            _surface = _root.AddComponent<CompoundGraspSurface>();
            _surface.objectId = 700;
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.Destroy(_root);
        }

        [UnityTest]
        public IEnumerator Registration_PartIds_StableAndDistinctFromObject()
        {
            Assert.That(_surface.PartCount, Is.EqualTo(0));
            Assert.That(_surface.RegisterPart(null), Is.False,
                "a null collider is refused");
            Assert.That(_surface.RegisterPart(MakePart("handle",
                Vector3.zero)), Is.True);
            Assert.That(_surface.RegisterPart(MakePart("bowl",
                new Vector3(0f, 0f, 0.2f))), Is.True);
            // duplicate registration is refused
            Assert.That(_surface.RegisterPart(
                _root.transform.Find("handle").GetComponent<Collider>()),
                Is.False, "the same collider cannot register twice");

            Assert.That(_surface.PartCount, Is.EqualTo(2));
            var ids = _surface.EnumerateParts();
            Assert.That(ids, Is.EqualTo(new[] { 0, 1 }),
                "part ids are the persistent registration ids (dense at " +
                "first registration)");
            Assert.That(_surface.ObjectId, Is.EqualTo(700),
                "the object id is distinct from the part ids");
            yield return null;
        }

        [UnityTest]
        public IEnumerator EnumerateParts_PersistentIds_SparseRemovalReorderReload()
        {
            // r3 (review hour18): EnumerateParts returns the PERSISTENT
            // part ids — query, export and enumeration share ONE identity,
            // sparse after removals, stable across reordering and reload.
            var a = MakePart("a", new Vector3(0f, 0f, 0f));
            var b = MakePart("b", new Vector3(0f, 0f, 0.3f));
            var c = MakePart("c", new Vector3(0f, 0f, 0.6f));
            Assert.That(_surface.RegisterPart(a), Is.True);
            Assert.That(_surface.RegisterPart(b), Is.True);
            Assert.That(_surface.RegisterPart(c), Is.True);
            int idA = _surface.PartIdOf(a);
            int idB = _surface.PartIdOf(b);
            int idC = _surface.PartIdOf(c);
            Assert.That(new[] { idA, idB, idC },
                Is.EqualTo(new[] { 0, 1, 2 }),
                "first registration is dense ascending");

            // REMOVE the FIRST part: the survivors KEEP their ids —
            // the enumeration is sparse {1, 2}, NOT a reindexed [0, 1]
            Assert.That(_surface.UnregisterPart(a), Is.True);
            Assert.That(_surface.EnumerateParts(),
                Is.EqualTo(new[] { idB, idC }),
                "enumeration is sparse after removal: surviving parts " +
                "keep their persistent ids");
            Assert.That(_surface.PartIdOf(b), Is.EqualTo(idB),
                "b's id is untouched by a's removal");
            Assert.That(_surface.PartIdOf(c), Is.EqualTo(idC),
                "c's id is untouched by a's removal");

            // query/export/enumerate share the same identity: a projection
            // onto b reports b's PERSISTENT id, and the export stamps the
            // same ids in ascending order
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.3f), 0.2f, out var obs), Is.True);
            Assert.That(obs.PartId, Is.EqualTo(idB),
                "the query reports the persistent id");
            var exported = _surface.ExportGeometry(
                new Vector3(0f, 0f, 0.3f));
            Assert.That(exported.Select(e => e.PartId).ToList(),
                Is.EqualTo(new[] { idB, idC }),
                "export stamps the same sparse persistent ids, ascending");

            // REORDER the survivors physically: ids follow the COLLIDER,
            // not the list position
            _surface.parts.Remove(b);
            _surface.parts.Add(b); // b moves to the end of the list
            Assert.That(_surface.PartIdOf(b), Is.EqualTo(idB),
                "reordering the list never reassigns ids");
            Assert.That(_surface.EnumerateParts(),
                Is.EqualTo(new[] { idB, idC }),
                "enumeration is unchanged by list reordering");

            // RELOAD cycle: a fresh surface whose serialized list already
            // holds the survivors (the saved-scene path) assigns ids in
            // list order on first use — deterministic and dense again
            var reloadedGo = new GameObject("reloaded-surface");
            var reloaded = reloadedGo.AddComponent<CompoundGraspSurface>();
            reloaded.parts.Add(b);
            reloaded.parts.Add(c);
            Assert.That(reloaded.EnumerateParts(),
                Is.EqualTo(new[] { 0, 1 }),
                "a reload assigns persistent ids in serialized list order");
            Assert.That(reloaded.PartIdOf(b), Is.EqualTo(0));
            Assert.That(reloaded.PartIdOf(c), Is.EqualTo(1));
            UnityEngine.Object.Destroy(reloadedGo);

            yield return null;
        }

        [UnityTest]
        public IEnumerator TryProjectSurface_NearestPart_WorldPointAndNormal()
        {
            _surface.RegisterPart(MakePart("handle", new Vector3(0f, 0f, 0f)));
            _surface.RegisterPart(MakePart("bowl", new Vector3(0f, 0f, 0.5f)));
            yield return null;

            // a probe off the bowl's FAR face must project onto the bowl,
            // not the first-registered handle — the nearest-part rule.
            // (the probe sits 0.3 m from the bowl face and 0.8 m from the
            // handle face, so the winner is unique — no distance tie)
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 1.3f), 0.5f,
                out var observation), Is.True,
                "a probe within range projects onto the nearest part");
            Assert.That(observation.PartId, Is.EqualTo(1),
                "the projection names the NEAREST part");
            Assert.That(observation.WorldNormal, Is.Not.EqualTo(Vector3.zero),
                "the projection carries a world normal");
            Assert.That(observation.DistanceM,
                Is.EqualTo(0.3f).Within(0.01f),
                "the distance is the real one");

            // out-of-range probe is refused
            Assert.That(_surface.TryProjectSurface(
                new Vector3(5f, 5f, 5f), 0.5f,
                out _), Is.False,
                "a probe beyond maxDistanceM projects nothing");

            // object id and part id both carried, distinct roles
            Assert.That(observation.ObjectId, Is.EqualTo(700));
            Assert.That(observation.Kind, Is.EqualTo("compound-part"));
            Assert.That(observation.Schema, Is.EqualTo(
                CompoundSurfaceObservation.SchemaVersion));
        }

        [UnityTest]
        public IEnumerator ExportGeometry_OrderedAndVersioned()
        {
            _surface.RegisterPart(MakePart("a", new Vector3(0f, 0f, 0f)));
            _surface.RegisterPart(MakePart("b", new Vector3(0f, 0f, 0.3f)));
            _surface.RegisterPart(MakePart("c", new Vector3(0f, 0f, 0.6f)));
            yield return null;

            var exported = _surface.ExportGeometry(new Vector3(0f, 0.1f, 0.3f));
            Assert.That(exported.Count, Is.EqualTo(3),
                "one observation per registered part, in part-id order");
            for (int i = 0; i < exported.Count; i++)
                Assert.That(exported[i].PartId, Is.EqualTo(i),
                    "the export order is the part-id order");
            Assert.That(exported[0].Schema, Does.Contain("1.0.0"),
                "the observations carry the schema version");
        }

        [UnityTest]
        public IEnumerator UnregisterPart_And_BrokenSet_Refusals()
        {
            var c = MakePart("only", Vector3.zero);
            _surface.RegisterPart(c);
            Assert.That(_surface.UnregisterPart(c), Is.True);
            Assert.That(_surface.PartCount, Is.EqualTo(0));

            // a broken (empty) set is refused by the validator
            Assert.Throws<InvalidOperationException>(
                () => _surface.ValidateOrThrow(),
                "an empty part set cannot answer queries");
            yield return null;
        }

        // ---- spec edge cases ------------------------------------------------

        [UnityTest]
        public IEnumerator EqualDistance_TieBreaksToLowestPartId()
        {
            _surface.RegisterPart(MakePart("left",
                new Vector3(0f, 0f, -1f)));
            _surface.RegisterPart(MakePart("right",
                new Vector3(0f, 0f, 1f)));
            yield return null;

            // the probe sits EXACTLY on the midplane: both parts are 0.5 m
            // away. The tie must break to the LOWEST part id, every time.
            for (int i = 0; i < 5; i++)
            {
                Assert.That(_surface.TryProjectSurface(
                    Vector3.zero, 1f, out var obs), Is.True);
                Assert.That(obs.PartId, Is.EqualTo(0),
                    "an equal-distance tie resolves to the lowest part id " +
                    "deterministically (query " + i + ")");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator NonfiniteQueries_AreRefused()
        {
            _surface.RegisterPart(MakePart("part", Vector3.zero));
            yield return null;

            Assert.That(_surface.TryProjectSurface(
                new Vector3(float.NaN, 0f, 0f), 1f,
                out _), Is.False, "a NaN query point is refused");
            Assert.That(_surface.TryProjectSurface(
                Vector3.zero, float.NaN,
                out _), Is.False, "a NaN max distance is refused");
            Assert.That(_surface.TryProjectSurface(
                new Vector3(float.PositiveInfinity, 0f, 0f), 1f,
                out _), Is.False, "an infinite query point is refused");
            Assert.Throws<ArgumentException>(
                () => _surface.ExportGeometry(
                    new Vector3(float.NaN, 0f, 0f)),
                "a nonfinite export probe is a typed refusal");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DisabledPart_IsSkipped_NoStaleHit()
        {
            var body = MakePart("body", Vector3.zero);
            var handle = MakePart("handle", new Vector3(0f, 0f, 0.4f));
            _surface.RegisterPart(body);
            _surface.RegisterPart(handle);
            yield return null;

            // with both enabled the nearer handle wins
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.55f), 0.5f, out var obs), Is.True);
            Assert.That(obs.PartId, Is.EqualTo(1));

            // disable the handle: its collider must NOT answer a stale hit
            handle.gameObject.SetActive(false);
            yield return null;
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.55f), 0.5f, out var fallback), Is.True,
                "the query falls through to a live part");
            Assert.That(fallback.PartId, Is.EqualTo(0),
                "the disabled part never answers");
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.55f), 0.04f, out _), Is.False,
                "a probe only reachable via the disabled part projects " +
                "nothing (no stale hit)");
        }

        [UnityTest]
        public IEnumerator RotatedScaledRoot_WorldGeometryFollows()
        {
            _surface.RegisterPart(MakePart("body", Vector3.zero));
            yield return null;

            // an UNSEEN transform: rotate the root 90° about Y, scale 2×.
            // The 1-m cube becomes a 2-m cube whose +Z face now points
            // at world +X (face plane x = 1.0).
            _root.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            _root.transform.localScale = new Vector3(2f, 2f, 2f);
            yield return null;
            Physics.SyncTransforms();

            // the GATE is generous so the geometry assertions below carry
            // the truth (the closest point must be the world-space face)
            Assert.That(_surface.TryProjectSurface(
                new Vector3(1.3f, 0f, 0f), 2f,
                out var obs), Is.True,
                "the projection resolves world geometry under an " +
                "unforeseen transform");
            Assert.That(obs.WorldPointM.x,
                Is.EqualTo(1f).Within(0.02f),
                "the closest point is the world-space face");
            Assert.That(obs.WorldNormal.x,
                Is.EqualTo(1f).Within(0.02f),
                "the world normal points out of the rotated face");
            Assert.That(obs.DistanceM,
                Is.EqualTo(0.3f).Within(0.02f),
                "the distance is measured in the transformed world");
        }

        [UnityTest]
        public IEnumerator PartOrderChange_PersistentIdsNeverReindex()
        {
            // r2 (review hour17): removal must NOT reindex survivors - the
            // old list-index semantics made a part's identity drift when
            // unrelated parts were removed.
            var a = MakePart("a", Vector3.zero);
            var b = MakePart("b", new Vector3(0f, 0f, 0.3f));
            _surface.RegisterPart(a);
            _surface.RegisterPart(b);
            int bId = _surface.PartIdOf(b);
            yield return null;

            _surface.UnregisterPart(a);
            Assert.That(_surface.PartIdOf(b), Is.EqualTo(bId),
                "the surviving part KEEPS its persistent id");
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.3f), 0.2f, out var obs), Is.True);
            Assert.That(obs.PartId, Is.EqualTo(bId),
                "the surviving part is addressable under the SAME id");
        }

        // ---- saved-scene integration: two objects, candidate-only policy ----

        static CompoundGraspSurface FindSurface(string objectName)
        {
            var go = GameObject.Find(objectName);
            return go != null ? go.GetComponent<CompoundGraspSurface>() : null;
        }

        static FingerContactEvent Contact(int objectId,
            FingerContactFinger finger, Vector3 point, Vector3 normal,
            ulong sequence)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Held,
                Hand = FingerContactHand.Right,
                Finger = finger,
                ObjectId = objectId,
                Point = point,
                Normal = normal,
                Time = sequence * 0.01,
                Sequence = sequence,
                TruthSource = FingerContactTruthSource.InferredContact,
                Region = FingerContactRegion.Tip,
            };
        }

        [UnityTest]
        public IEnumerator SavedLabScene_TwoObjectsStayDistinct_PolicyGetsCandidatesOnly()
        {
            SceneManager.LoadScene(
                "Assets/VirtualHand/Scenes/Diagnostics/CompoundObjectLab.unity");
            yield return null;
            yield return null;

            var cup = FindSurface("CupRoot_objectId701");
            var key = FindSurface("KeyRoot_objectId702");
            Assert.That(cup, Is.Not.Null,
                "the saved scene carries the cup compound surface");
            Assert.That(key, Is.Not.Null,
                "the saved scene carries the key compound surface");
            Assert.That(cup.PartCount, Is.EqualTo(2),
                "cup body + handle = two registered parts");
            Assert.That(key.PartCount, Is.EqualTo(2),
                "key shaft + bow = two registered parts");
            Assert.That(cup.ObjectId, Is.EqualTo(701));
            Assert.That(key.ObjectId, Is.EqualTo(702));

            // cross-object probing: each surface answers with ITS OWN id,
            // never the other's — two objects never merge.
            Assert.That(cup.TryProjectSurface(
                new Vector3(-0.095f, 0.09f, 0f), 0.1f,
                out var cupObs), Is.True,
                "a probe on the cup handle resolves the cup surface");
            Assert.That(cupObs.ObjectId, Is.EqualTo(701));
            Assert.That(cupObs.PartId, Is.EqualTo(1),
                "the handle is cup part 1");
            Assert.That(key.TryProjectSurface(
                new Vector3(0.15f - 0.06f, 0.03f, 0.02f), 0.05f,
                out var keyObs), Is.True,
                "a probe on the key resolves the key surface");
            Assert.That(keyObs.ObjectId, Is.EqualTo(702));
            Assert.That(keyObs.PartId, Is.EqualTo(1),
                "the bow is key part 1");

            // candidate-only policy integration: shape InferredContact
            // events from the cup observations and hand them to the
            // ACCEPTED GeometricGraspPolicy. The policy classifies; it
            // never grants ownership, and a foreign-object event in the
            // set is filtered by object id, never merged.
            var set = new GraspContactSet { ObjectId = 701 };
            set.Contacts.Add(Contact(701, FingerContactFinger.Thumb,
                new Vector3(-0.095f, 0.09f - 0.01f, 0f),
                Vector3.up, 1));
            set.Contacts.Add(Contact(701, FingerContactFinger.Index,
                new Vector3(-0.095f, 0.09f + 0.01f, 0f),
                Vector3.down, 2));
            // the key's contact rides along in the RAW set — the policy
            // must ignore it (object-id filter), the cup candidate is
            // unaffected.
            set.Contacts.Add(Contact(702, FingerContactFinger.Middle,
                new Vector3(0f, 0f, 0f), Vector3.forward, 3));

            var candidate = GeometricGraspPolicy.EvaluateCandidate(set);
            Assert.That(candidate.ObjectId, Is.EqualTo(701),
                "the candidate names the cup object");
            Assert.That(candidate.Fingers.Exists(
                    f => f == FingerContactFinger.Thumb), Is.True,
                "the thumb contact lands in the candidate");
            Assert.That(candidate.Fingers.Exists(
                    f => f == FingerContactFinger.Middle), Is.False,
                "the foreign-object contact never leaks into the candidate");

            // same-direction multi-contact NEGATIVE case: two contacts
            // with identical normals cannot oppose — no grasp candidate.
            var negative = new GraspContactSet { ObjectId = 701 };
            negative.Contacts.Add(Contact(701, FingerContactFinger.Thumb,
                new Vector3(-0.095f, 0.09f - 0.01f, 0f), Vector3.up, 4));
            negative.Contacts.Add(Contact(701, FingerContactFinger.Index,
                new Vector3(-0.095f, 0.09f - 0.02f, 0f), Vector3.up, 5));
            var negativeCandidate =
                GeometricGraspPolicy.EvaluateCandidate(negative);
            Assert.That(negativeCandidate.IsGrasp, Is.False,
                "same-direction multi-contact is not a grasp");

            // machine-readable versioned geometry manifest, from THIS run
            WriteGeometryTrace(cup, cupObs, key, keyObs);
            yield return CaptureScenePng();
        }

        static void WriteGeometryTrace(CompoundGraspSurface cup,
            CompoundSurfaceObservation cupObs, CompoundGraspSurface key,
            CompoundSurfaceObservation keyObs)
        {
            const string invariant = "0.000000";
            var json = "{\n" +
                "  \"schema\": \"" +
                CompoundSurfaceObservation.SchemaVersion + "\",\n" +
                "  \"note\": \"software-only collider geometry; " +
                "candidate observations for GeometricGraspPolicy; " +
                "provenance CONFIGURED_SOFTWARE_PROFILE; no user " +
                "measurement, no force claim\",\n" +
                "  \"objects\": [\n" +
                "    { \"objectId\": " + cup.ObjectId +
                ", \"partCount\": " + cup.PartCount +
                ", \"selectedPartId\": " + cupObs.PartId +
                ", \"worldPointM\": [" +
                    cupObs.WorldPointM.x.ToString(invariant,
                        CultureInfo.InvariantCulture) + ", " +
                    cupObs.WorldPointM.y.ToString(invariant,
                        CultureInfo.InvariantCulture) + ", " +
                    cupObs.WorldPointM.z.ToString(invariant,
                        CultureInfo.InvariantCulture) + "]," +
                " \"distanceM\": " + cupObs.DistanceM.ToString(invariant,
                    CultureInfo.InvariantCulture) + " },\n" +
                "    { \"objectId\": " + key.ObjectId +
                ", \"partCount\": " + key.PartCount +
                ", \"selectedPartId\": " + keyObs.PartId +
                ", \"worldPointM\": [" +
                    keyObs.WorldPointM.x.ToString(invariant,
                        CultureInfo.InvariantCulture) + ", " +
                    keyObs.WorldPointM.y.ToString(invariant,
                        CultureInfo.InvariantCulture) + ", " +
                    keyObs.WorldPointM.z.ToString(invariant,
                        CultureInfo.InvariantCulture) + "]," +
                " \"distanceM\": " + keyObs.DistanceM.ToString(invariant,
                    CultureInfo.InvariantCulture) + " }\n" +
                "  ]\n" +
                "}\n";
            var dir = Path.Combine(Application.dataPath,
                "..", "evidence", "GLM-H09-112");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "geometry-trace.json"),
                json);
        }

        static IEnumerator CaptureScenePng()
        {
            // batchmode-reliable capture: explicitly render the saved lab's
            // own camera (it shows the labelled parts) into a texture and
            // write the PNG into the task evidence directory
            yield return null;
            var cam = UnityEngine.Object.FindObjectOfType<Camera>();
            if (cam == null) yield break;
            var rt = RenderTexture.GetTemporary(1200, 900, 24);
            var previousActive = RenderTexture.active;
            var previousTarget = cam.targetTexture;
            var rect = cam.rect;
            var tex = new Texture2D(rt.width, rt.height,
                TextureFormat.RGB24, false);
            try
            {
                cam.rect = new Rect(0f, 0f, 1f, 1f);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                var dir = Path.Combine(Application.dataPath,
                    "..", "evidence", "GLM-H09-112");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "scene.png"),
                    tex.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture = previousTarget;
                cam.rect = rect;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(tex);
            }
        }
        // ---- r2 (review hour17): persistent identity + honest normals ----

        [UnityTest]
        public IEnumerator PartIds_SurviveRemoval_AndReordering()
        {
            var handle = MakePart("handle", Vector3.zero);
            var bowl = MakePart("bowl", new Vector3(0f, 0f, 0.5f));
            var lid = MakePart("lid", new Vector3(0f, 0.4f, 0f));
            Assert.That(_surface.RegisterPart(handle), Is.True);
            Assert.That(_surface.RegisterPart(bowl), Is.True);
            Assert.That(_surface.RegisterPart(lid), Is.True);
            int handleId = _surface.PartIdOf(handle);
            int lidId = _surface.PartIdOf(lid);

            // remove the MIDDLE part: the others keep their ids
            Assert.That(_surface.UnregisterPart(bowl), Is.True);
            Assert.That(_surface.PartIdOf(handle), Is.EqualTo(handleId),
                "removing another part does not change this part's id");
            Assert.That(_surface.PartIdOf(lid), Is.EqualTo(lidId),
                "removal/reordering never rewrites persistent identity");

            // a NEW part gets a FRESH id - the removed id is not recycled
            var extra = MakePart("extra", new Vector3(0f, -0.4f, 0f));
            Assert.That(_surface.RegisterPart(extra), Is.True);
            Assert.That(_surface.PartIdOf(extra),
                Is.GreaterThan(handleId),
                "new ids are monotonic: a removed id is never reused");

            // queries carry the PERSISTENT id after the removal
            Assert.That(_surface.TryProjectSurface(Vector3.zero, 1f,
                out var obs), Is.True);
            Assert.That(obs.PartId, Is.EqualTo(handleId),
                "the observation carries the persistent id");
            yield return null;
        }

        [UnityTest]
        public IEnumerator RotatedPart_NormalIsGeometric_NotTransformUp()
        {
            // a rotated part: its transform.up points sideways, but the
            // geometric normal of the queried face must follow the geometry
            var part = MakePart("rotated", new Vector3(0f, 0f, 0.2f));
            part.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            _surface.RegisterPart(part);

            // query from +Z (the part's LOCAL -Z face, rotated to world -X?
            // no: rotate the QUERY instead and assert the normal follows
            // GEOMETRY, never transform.up)
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.2f + 0.05f), 1f, out var obs), Is.True);
            Assert.That(obs.WorldNormal, Is.Not.EqualTo(part.transform.up),
                "the normal is NOT the collider's transform.up");
            Assert.That(Mathf.Abs(Vector3.Dot(obs.WorldNormal,
                part.transform.up)), Is.LessThan(0.5f),
                "the geometric normal stays orthogonal to the rotated up");
            yield return null;
        }

        [UnityTest]
        public IEnumerator OnSurfaceQuery_TypedUnavailableNormal()
        {
            // a query exactly ON the surface has no real world normal:
            // typed unavailable (zero normal + Kind suffix), never a
            // borrowed transform.up
            var part = MakePart("flat", new Vector3(0f, 0f, 0.2f));
            _surface.RegisterPart(part);
            // the cube's OWN face plane: query point exactly on +Z face
            var onSurface = new Vector3(0f, 0f, 0.2f + 0.5f);
            Assert.That(_surface.TryProjectSurface(onSurface, 1f,
                out var obs), Is.True,
                "an on-surface query still returns the observation");
            Assert.That(obs.WorldNormal, Is.EqualTo(Vector3.zero),
                "no real normal exists: zero, never a borrowed axis");
            Assert.That(obs.Kind,
                Is.EqualTo("compound-part/normal-unavailable"),
                "the unavailability is typed in the Kind label");
            yield return null;
        }

        [UnityTest]
        public IEnumerator OutsideQuery_NormalIsRealGeometricDirection()
        {
            var part = MakePart("cube", new Vector3(0f, 0f, 0.2f));
            _surface.RegisterPart(part);
            // 5 cm outside the +Z face, straight along the world normal
            Assert.That(_surface.TryProjectSurface(
                new Vector3(0f, 0f, 0.2f + 0.5f + 0.05f), 1f,
                out var obs), Is.True);
            Assert.That(obs.WorldNormal, Is.EqualTo(new Vector3(0f, 0f, 1f))
                .Within(1e-3f),
                "the normal is the true geometric direction from surface " +
                "to query");
            Assert.That(obs.Kind, Is.EqualTo("compound-part"));
            yield return null;
        }
    }
}
