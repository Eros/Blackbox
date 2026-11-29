using System;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    internal enum SerializerKind : byte
    {
        None,
        Transform,
        Rigidbody,
        Rigidbody2D,
        Animator,
        Fields,
    }

    internal static class Serializers
    {
        // Each serializer's schema version, indexed by SerializerKind and written with every component it writes. When one
        // serializer's layout changes, bump only its entry and branch on the version in its reader, so captures taken
        // before the change still load; the format fixture tests keep the old files honest.
        private static readonly byte[] Versions = { 1, 1, 1, 1, 1, 1 };

        public static byte VersionOf(SerializerKind kind) => Versions[(int)kind];

        // Package MonoBehaviours (URP, UI, TextMeshPro) keep internal caches that are unsafe to overwrite, so only user code is field-walked.
        public static SerializerKind KindOf(Component component) => component switch
        {
            Transform => SerializerKind.Transform,
            Rigidbody => SerializerKind.Rigidbody,
            Rigidbody2D => SerializerKind.Rigidbody2D,
            Animator => SerializerKind.Animator,
            MonoBehaviour when !ManagedTypes.IsEngineAssembly(component.GetType().Assembly) => SerializerKind.Fields,
            _ => SerializerKind.None,
        };

        // Authored components whose runtime state is only their enabled flag; listing them would bury real gaps in the report.
        public static bool IsStateless(Component component) =>
            component is MeshFilter or Renderer or Collider or Collider2D or Light or Camera or AudioListener
            || component.GetType().Namespace is { } name && (name.StartsWith("UnityEngine.Rendering", StringComparison.Ordinal) || name == "Unity.Scenes");

        public static byte EnabledState(Component component) => component switch
        {
            Behaviour behaviour => State(behaviour.enabled),
            Collider collider => State(collider.enabled),
            Renderer renderer => State(renderer.enabled),
            _ => 0,
        };

        // Returns whether this enabled a component that was disabled, which may still have Start to run.
        public static bool ApplyEnabledState(Component component, byte state)
        {
            if (state == 0 || EnabledState(component) == state)
                return false;

            var enabled = state == 2;
            switch (component)
            {
                case Behaviour behaviour:
                    behaviour.enabled = enabled;
                    break;
                case Collider collider:
                    collider.enabled = enabled;
                    break;
                case Renderer renderer:
                    renderer.enabled = enabled;
                    break;
            }

            return enabled;
        }

        public static void Write(SerializerKind kind, Component component, SnapshotWriter writer, FieldWriter fields, CoverageReport report)
        {
            switch (kind)
            {
                case SerializerKind.Transform:
                    WriteTransform((Transform)component, writer);
                    break;
                case SerializerKind.Rigidbody:
                    WriteRigidbody((Rigidbody)component, writer);
                    break;
                case SerializerKind.Rigidbody2D:
                    WriteRigidbody2D((Rigidbody2D)component, writer);
                    break;
                case SerializerKind.Animator:
                    WriteAnimator((Animator)component, writer, report);
                    break;
                case SerializerKind.Fields:
                    fields.WriteMembers(component, component.GetType());
                    break;
            }
        }

        public static void Read(SerializerKind kind, Component component, SnapshotReader reader, FieldReader fields, CoverageReport report)
        {
            switch (kind)
            {
                case SerializerKind.Transform:
                    ReadTransform((Transform)component, reader);
                    break;
                case SerializerKind.Rigidbody:
                    ReadRigidbody((Rigidbody)component, reader);
                    break;
                case SerializerKind.Rigidbody2D:
                    ReadRigidbody2D((Rigidbody2D)component, reader);
                    break;
                case SerializerKind.Animator:
                    ReadAnimator((Animator)component, reader, report);
                    break;
                case SerializerKind.Fields:
                    fields.ReadMembers(component, component.GetType());
                    break;
            }
        }

        private static byte State(bool enabled) => enabled ? (byte)2 : (byte)1;

        private static void WriteTransform(Transform transform, SnapshotWriter writer)
        {
            writer.Write(transform.localPosition);
            writer.Write(transform.localRotation);
            writer.Write(transform.localScale);
            var rect = transform as RectTransform;
            writer.Write(rect != null);
            if (rect == null)
                return;
            writer.Write(rect.anchorMin);
            writer.Write(rect.anchorMax);
            writer.Write(rect.pivot);
            writer.Write(rect.sizeDelta);
            writer.Write(rect.anchoredPosition);
        }

        private static void ReadTransform(Transform transform, SnapshotReader reader)
        {
            transform.SetLocalPositionAndRotation(reader.ReadVector3(), reader.ReadQuaternion());
            transform.localScale = reader.ReadVector3();
            if (!reader.ReadBoolean() || transform is not RectTransform rect)
                return;
            rect.anchorMin = reader.ReadVector2();
            rect.anchorMax = reader.ReadVector2();
            rect.pivot = reader.ReadVector2();
            rect.sizeDelta = reader.ReadVector2();
            rect.anchoredPosition = reader.ReadVector2();
        }

        private static void WriteRigidbody(Rigidbody body, SnapshotWriter writer)
        {
            writer.Write(body.position);
            writer.Write(body.rotation);
            writer.Write(body.linearVelocity);
            writer.Write(body.angularVelocity);
            writer.Write(body.isKinematic);
            writer.Write(body.IsSleeping());
        }

        private static void ReadRigidbody(Rigidbody body, SnapshotReader reader)
        {
            var position = reader.ReadVector3();
            var rotation = reader.ReadQuaternion();
            var linearVelocity = reader.ReadVector3();
            var angularVelocity = reader.ReadVector3();
            var kinematic = reader.ReadBoolean();
            var sleeping = reader.ReadBoolean();

            body.isKinematic = kinematic;
            body.position = position;
            body.rotation = rotation;
            if (!kinematic)
            {
                body.linearVelocity = linearVelocity;
                body.angularVelocity = angularVelocity;
            }

            if (sleeping)
                body.Sleep();
            else
                body.WakeUp();
        }

        private static void WriteRigidbody2D(Rigidbody2D body, SnapshotWriter writer)
        {
            writer.Write(body.position);
            writer.Write(body.rotation);
            writer.Write(body.linearVelocity);
            writer.Write(body.angularVelocity);
            writer.Write((int)body.bodyType);
            writer.Write(body.IsSleeping());
        }

        private static void ReadRigidbody2D(Rigidbody2D body, SnapshotReader reader)
        {
            var position = reader.ReadVector2();
            var rotation = reader.ReadSingle();
            var linearVelocity = reader.ReadVector2();
            var angularVelocity = reader.ReadSingle();
            var bodyType = (RigidbodyType2D)reader.ReadInt32();
            var sleeping = reader.ReadBoolean();

            body.bodyType = bodyType;
            body.position = position;
            body.rotation = rotation;
            if (bodyType != RigidbodyType2D.Static)
            {
                body.linearVelocity = linearVelocity;
                body.angularVelocity = angularVelocity;
            }

            if (sleeping)
                body.Sleep();
            else
                body.WakeUp();
        }

        // Transitions in progress are not captured; each layer resumes in its current state at the captured time.
        private static void WriteAnimator(Animator animator, SnapshotWriter writer, CoverageReport report)
        {
            var ready = animator.isInitialized && animator.runtimeAnimatorController != null;
            var layers = ready ? animator.layerCount : 0;
            writer.Write(layers);
            for (var i = 0; i < layers; i++)
            {
                if (animator.IsInTransition(i))
                    report.Add($"{animator.name}.Animator", "is partway through a transition; it resumes in the state it was leaving");
                var state = animator.GetCurrentAnimatorStateInfo(i);
                writer.Write(state.fullPathHash);
                writer.Write(state.normalizedTime);
                writer.Write(animator.GetLayerWeight(i));
            }

            var parameters = ready ? animator.parameters : Array.Empty<AnimatorControllerParameter>();
            writer.Write(parameters.Length);
            foreach (var parameter in parameters)
            {
                writer.Write(parameter.nameHash);
                writer.Write((byte)parameter.type);
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Float:
                        writer.Write(animator.GetFloat(parameter.nameHash));
                        break;
                    case AnimatorControllerParameterType.Int:
                        writer.Write(animator.GetInteger(parameter.nameHash));
                        break;
                    default:
                        writer.Write(animator.GetBool(parameter.nameHash));
                        break;
                }
            }
        }

        private static void ReadAnimator(Animator animator, SnapshotReader reader, CoverageReport report)
        {
            var ready = animator.isInitialized && animator.runtimeAnimatorController != null;
            var layers = reader.ReadInt32();
            if (layers > 0 && !ready)
                report.Add($"{animator.name}.Animator", "animator is not initialised after the restore; its state was not applied");

            var states = new (int Hash, float Time, float Weight)[layers];
            for (var i = 0; i < layers; i++)
                states[i] = (reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle());

            var parameterCount = reader.ReadInt32();
            for (var i = 0; i < parameterCount; i++)
            {
                var hash = reader.ReadInt32();
                switch ((AnimatorControllerParameterType)reader.ReadByte())
                {
                    case AnimatorControllerParameterType.Float:
                    {
                        var value = reader.ReadSingle();
                        if (ready)
                            animator.SetFloat(hash, value);
                        break;
                    }
                    case AnimatorControllerParameterType.Int:
                    {
                        var value = reader.ReadInt32();
                        if (ready)
                            animator.SetInteger(hash, value);
                        break;
                    }
                    case AnimatorControllerParameterType.Trigger:
                    {
                        var set = reader.ReadBoolean();
                        if (ready && set)
                            animator.SetTrigger(hash);
                        else if (ready)
                            animator.ResetTrigger(hash);
                        break;
                    }
                    default:
                    {
                        var value = reader.ReadBoolean();
                        if (ready)
                            animator.SetBool(hash, value);
                        break;
                    }
                }
            }

            if (!ready)
                return;

            for (var i = 0; i < Math.Min(layers, animator.layerCount); i++)
            {
                if (i > 0)
                    animator.SetLayerWeight(i, states[i].Weight);
                animator.Play(states[i].Hash, i, states[i].Time);
            }

            animator.Update(0f);
        }
    }
}
