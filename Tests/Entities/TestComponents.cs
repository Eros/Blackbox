using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace Nerdova.Blackbox.Entities.Tests
{
    public struct TestMover : IComponentData
    {
        public float3 Position;
        public float3 Velocity;
    }

    public struct TestTarget : IComponentData
    {
        public Entity Value;
    }

    public struct TestTrail : IBufferElementData
    {
        public int Value;
    }

    public struct TestAlive : IComponentData, IEnableableComponent
    {
    }

    public struct TestTeam : ISharedComponentData
    {
        public int Value;
    }

    public class TestNotes : IComponentData
    {
        public List<string> Lines = new();
    }

    [DisableAutoCreation]
    public partial struct TestMoverSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var deltaTime = SystemAPI.Time.DeltaTime;
            foreach (var mover in SystemAPI.Query<RefRW<TestMover>>())
                mover.ValueRW.Position += mover.ValueRO.Velocity * deltaTime;
        }
    }
}
