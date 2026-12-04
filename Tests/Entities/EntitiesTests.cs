using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace Nerdova.Blackbox.Entities.Tests
{
    public class EntitiesTests
    {
        // Reflection: Entities 6.6+ marks class IComponentData access obsolete as an error, but it still works at runtime.
        private object CallManaged(string name, params object[] args) => typeof(EntityManagerManagedComponentExtensions).GetMethods()
            .First(method => method.Name == name && method.IsGenericMethodDefinition && method.GetParameters().Length == args.Length + 1 && method.GetParameters()[1].ParameterType == typeof(Entity))
            .MakeGenericMethod(typeof(TestNotes)).Invoke(null, new object[] { EntityManager }.Concat(args).ToArray());

        private TestNotes GetNotes(Entity entity) => (TestNotes)CallManaged("GetComponentData", entity);

        private readonly List<GameObject> _objects = new();
        private World _world;
        private SystemHandle _system;

        private EntityManager EntityManager => _world.EntityManager;

        [SetUp]
        public void SetUp()
        {
            _world = World.DefaultGameObjectInjectionWorld;
            _system = _world.CreateSystem<TestMoverSystem>();
            _world.GetExistingSystemManaged<SimulationSystemGroup>().AddSystemToUpdateList(_system);
        }

        [TearDown]
        public void TearDown()
        {
            _world.GetExistingSystemManaged<SimulationSystemGroup>().RemoveSystemFromUpdateList(_system);
            _world.DestroySystem(_system);
            using var query = EntityManager.CreateEntityQuery(new EntityQueryDesc { Any = new ComponentType[] { typeof(TestMover), typeof(TestTarget) } });
            EntityManager.DestroyEntity(query);
            foreach (var gameObject in _objects)
                Object.Destroy(gameObject);
            _objects.Clear();
        }

        [UnityTest]
        public IEnumerator HybridSceneRestoresAndResumes()
        {
            var target = EntityManager.CreateEntity(typeof(TestMover));
            EntityManager.SetComponentData(target, new TestMover { Velocity = new float3(1f, 0f, 0f) });

            var walker = EntityManager.CreateEntity(typeof(TestMover), typeof(TestTarget), typeof(TestAlive));
            EntityManager.SetComponentData(walker, new TestMover { Position = new float3(0f, 5f, 0f), Velocity = new float3(0f, 1f, 0f) });
            EntityManager.SetComponentData(walker, new TestTarget { Value = target });
            var trail = EntityManager.AddBuffer<TestTrail>(walker);
            trail.Add(new TestTrail { Value = 1 });
            trail.Add(new TestTrail { Value = 2 });
            CallManaged("AddComponentData", walker, new TestNotes { Lines = { "hello" } });
            EntityManager.AddSharedComponent(walker, new TestTeam { Value = 2 });

            var follower = new GameObject("Follower", typeof(SnapshotId), typeof(EntityFollower)).GetComponent<EntityFollower>();
            _objects.Add(follower.gameObject);
            follower.target = target;
            yield return null;

            var snapshot = Blackbox.Capture("test-entities");
            var capturedHeight = EntityManager.GetComponentData<TestMover>(walker).Position.y;

            EntityManager.DestroyEntity(target);
            var extra = EntityManager.CreateEntity(typeof(TestMover));
            EntityManager.SetComponentData(walker, new TestMover { Position = new float3(100f), Velocity = new float3(0f, 1f, 0f) });
            EntityManager.SetComponentEnabled<TestAlive>(walker, false);
            EntityManager.GetBuffer<TestTrail>(walker).Add(new TestTrail { Value = 3 });
            GetNotes(walker).Lines.Add("junk");
            EntityManager.SetSharedComponent(walker, new TestTeam { Value = 5 });
            follower.target = Entity.Null;
            yield return null;

            yield return Blackbox.Restore(snapshot);

            Assert.IsFalse(EntityManager.Exists(extra), "the entity created after the capture is destroyed");
            var restoredTarget = EntityManager.GetComponentData<TestTarget>(walker).Value;
            Assert.IsTrue(EntityManager.Exists(restoredTarget), "the destroyed entity is re-created and the reference remapped to it");
            Assert.AreNotEqual(target, restoredTarget);
            Assert.AreEqual(restoredTarget, follower.target, "a MonoBehaviour's Entity field follows the re-created entity");
            Assert.AreEqual(new float3(1f, 0f, 0f), EntityManager.GetComponentData<TestMover>(restoredTarget).Velocity);
            Assert.That(EntityManager.GetComponentData<TestMover>(walker).Position.y, Is.InRange(capturedHeight, capturedHeight + 0.5f));
            Assert.IsTrue(EntityManager.IsComponentEnabled<TestAlive>(walker));
            CollectionAssert.AreEqual(new[] { 1, 2 }, EntityManager.GetBuffer<TestTrail>(walker).AsNativeArray().ToArray().Select(element => element.Value));
            CollectionAssert.AreEqual(new[] { "hello" }, GetNotes(walker).Lines);
            Assert.AreEqual(2, EntityManager.GetSharedComponent<TestTeam>(walker).Value);

            var restoredHeight = EntityManager.GetComponentData<TestMover>(walker).Position.y;
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.Greater(EntityManager.GetComponentData<TestMover>(walker).Position.y, restoredHeight, "systems keep running after the restore");
        }

        [UnityTest]
        public IEnumerator FilteredComponentsKeepTheirLiveValues()
        {
            var entity = EntityManager.CreateEntity(typeof(TestMover));
            EntityManager.AddBuffer<TestTrail>(entity).Add(new TestTrail { Value = 1 });
            Blackbox.Filter.ExcludedComponentTypes.Add(typeof(TestTrail).FullName);
            try
            {
                var snapshot = Blackbox.Capture("test-entity-filter");
                EntityManager.GetBuffer<TestTrail>(entity).Add(new TestTrail { Value = 2 });
                EntityManager.SetComponentData(entity, new TestMover { Position = new float3(9f) });
                yield return Blackbox.Restore(snapshot);
            }
            finally
            {
                Blackbox.Filter.ExcludedComponentTypes.Remove(typeof(TestTrail).FullName);
            }

            Assert.AreEqual(float3.zero, EntityManager.GetComponentData<TestMover>(entity).Position, "unfiltered components are restored");
            Assert.IsTrue(EntityManager.HasBuffer<TestTrail>(entity), "a filtered component stays on the entity");
            Assert.AreEqual(2, EntityManager.GetBuffer<TestTrail>(entity).Length, "a filtered component keeps its live value");
        }

        [UnityTest]
        public IEnumerator MeasureEntityBudgets()
        {
            using (var entities = EntityManager.CreateEntity(EntityManager.CreateArchetype(typeof(TestMover), typeof(TestTrail)), 10000, Allocator.Temp))
            {
                foreach (var entity in entities)
                    EntityManager.GetBuffer<TestTrail>(entity).Add(new TestTrail { Value = entity.Index });
            }

            yield return null;
            Blackbox.Capture("test-entity-warmup");
            var stopwatch = Stopwatch.StartNew();
            var snapshot = Blackbox.Capture("test-entity-budget");
            var captureMs = stopwatch.Elapsed.TotalMilliseconds;

            stopwatch.Restart();
            Blackbox.Restore(snapshot);
            var restoreMs = stopwatch.Elapsed.TotalMilliseconds;

            Debug.Log($"Blackbox budgets for 10,000 entities: capture {captureMs:0.00} ms, restore {restoreMs:0.00} ms, {snapshot.SizeInBytes / 1024f:0.0} KB");
        }
    }
}
