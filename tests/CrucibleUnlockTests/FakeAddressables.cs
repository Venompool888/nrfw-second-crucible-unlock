using System;
using System.Runtime.CompilerServices;
using Il2CppMoon.Pooling;

namespace UnityEngine.ResourceManagement.AsyncOperations
{
    internal struct AsyncOperationHandle
    {
        internal PoolingSystem.Op Op;
        public static implicit operator AsyncOperationHandle(PoolingSystem.Op op) => new AsyncOperationHandle { Op = op };
    }
}

namespace UnityEngine.AddressableAssets
{
    internal static class Addressables
    {
        private static readonly ConditionalWeakTable<PoolingSystem.Op, object> Returned = new();
        internal static int Releases;
        internal static void Release(ResourceManagement.AsyncOperations.AsyncOperationHandle handle)
        {
            Returned.Add(handle.Op, handle.Op); // a double return must fail the harness
            ++Releases;
        }
    }
}
