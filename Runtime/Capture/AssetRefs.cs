using Nerdova.Blackbox.Core;
using UnityEngine;

namespace Nerdova.Blackbox.Capture
{
    internal enum RefKind : byte
    {
        Null,
        Scene,
        Asset,
        Session,
        Unresolved,
    }

    internal static class AssetRefs
    {
        public static void Write(SnapshotWriter writer, Object obj)
        {
#if UNITY_EDITOR
            var found = UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out var guid, out long localId);
#else
            var found = AssetRegistry.TryGetId(obj, out var guid, out var localId);
#endif
            if (found)
            {
                writer.Write((byte)RefKind.Asset);
                writer.WriteName(guid);
                writer.Write(localId);
                return;
            }

            writer.Write((byte)RefKind.Session);
            writer.Write(BlackboxSession.Current.Objects.Register(obj));
        }

        public static void WriteGuid(SnapshotWriter writer, string guid)
        {
            writer.Write((byte)RefKind.Asset);
            writer.WriteName(guid);
            writer.Write(0L);
        }

        public static bool TryRead(RefKind kind, SnapshotReader reader, bool sameSession, out Object result)
        {
            switch (kind)
            {
                case RefKind.Asset:
                {
                    var guid = reader.ReadName();
                    var localId = reader.ReadInt64();
                    result = Load(guid, localId);
                    return result != null;
                }
                case RefKind.Session:
                {
                    var index = reader.ReadInt32();
                    result = sameSession ? BlackboxSession.Current.Objects.Get(index) : null;
                    return result != null;
                }
                default:
                    result = null;
                    return false;
            }
        }

        private static Object Load(string guid, long localId)
        {
#if UNITY_EDITOR
            var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
                return null;
            if (localId == 0)
                return UnityEditor.AssetDatabase.LoadMainAssetAtPath(path);
            foreach (var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path))
                if (UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out _, out long id) && id == localId)
                    return asset;
            return null;
#else
            return AssetRegistry.Find(guid, localId);
#endif
        }
    }
}
