using System;
using System.Collections.Concurrent;
using System.Reflection;
using UnityEngine;

namespace ThatsLit.Helpers
{
    internal static class ComponentHelpers
    {
        private static readonly ConcurrentDictionary<Type, MethodInfo> DisposeMethods = new ConcurrentDictionary<Type, MethodInfo>();

        public static T AddOrDestroyComponent<T, K>(T component, K condition) where T : Component where K : Component
        {
            if (component == null && condition != null)
            {
                component = GetOrAddComponent<T, K>(condition);
            }
            else if (component != null && condition == null)
            {
                DestroyComponent(component);
                return null;
            }
            return component;
        }

        public static void DestroyComponent<T>(T component) where T : Component
        {
            if (component == null)
            {
                Logger.LogDebug("Component is already null, no need to dispose");
                return;
            }

            try
            {
                if (component is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                else if (TryGetDisposeMethod(component.GetType(), out var disposeMethod))
                {
                    disposeMethod.Invoke(component, null);
                }
            }
            catch (Exception ex)
            {
                LogError(ex, "Dispose");
            }

            if (component != null)
            {
                try
                {
                    UnityEngine.Object.Destroy(component);
                }
                catch (Exception ex)
                {
                    LogError(ex, "Destroy");
                }
            }
        }

        private static bool TryGetDisposeMethod(Type type, out MethodInfo methodInfo)
        {
            methodInfo = DisposeMethods.GetOrAdd(type, t =>
            {
                var found = t.GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (found != null)
                {
                    Logger.LogDebug($"Caching Dispose Method {t.FullName}");
                }
                return found;
            });
            return methodInfo != null;
        }

        private static void LogError(Exception ex, string message)
        {
            Logger.LogError($"{message} Error: {ex}");
        }

        public static T GetOrAddComponent<T, K>(K original) where T : Component where K : Component
        {
            if (original == null) return null;
            var existing = original.GetComponent<T>();
            return existing != null ? existing : original.gameObject.AddComponent<T>();
        }
    }
}
