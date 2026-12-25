using System;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ThatsLit
{
    internal static class NativeAsyncGpuReadback
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CommandBufferRequestAsyncReadback7InjectedDelegate(
            IntPtr _unity_self,
            IntPtr src,
            int mipIndex,
            int x,
            int width,
            int y,
            int height,
            int z,
            int depth,
            GraphicsFormat dstFormat,
            IntPtr callback,
            IntPtr nativeArrayData);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CommandBufferRequestAsyncReadback6InjectedDelegate(
            IntPtr _unity_self,
            IntPtr src,
            int mipIndex,
            int x,
            int width,
            int y,
            int height,
            int z,
            int depth,
            IntPtr callback,
            IntPtr nativeArrayData);

        private const string ICallWaitAllRequests = "UnityEngine.Rendering.AsyncGPUReadback::WaitAllRequests";
        private const string ICallCmdReq7Injected = "UnityEngine.Rendering.CommandBuffer::Internal_RequestAsyncReadback_7_Injected";
        private const string ICallCmdReq6Injected = "UnityEngine.Rendering.CommandBuffer::Internal_RequestAsyncReadback_6_Injected";
        private const string ICallCmdReq4Injected = "UnityEngine.Rendering.CommandBuffer::Internal_RequestAsyncReadback_4_Injected";
        private const string ICallCmdReq3Injected = "UnityEngine.Rendering.CommandBuffer::Internal_RequestAsyncReadback_3_Injected";

        private static bool _initialized;
        private static CommandBufferRequestAsyncReadback7InjectedDelegate _cmdReq7Injected;
        private static CommandBufferRequestAsyncReadback6InjectedDelegate _cmdReq6Injected;

        internal static string SelectedBackend { get; private set; } = "none";
        internal static bool IsAvailable => _cmdReq7Injected != null || _cmdReq6Injected != null;

        private static IntPtr ResolveSafe(string signature)
        {
            try
            {
                return IL2CPP.il2cpp_resolve_icall(signature);
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        internal static void TryInitialize(ManualLogSource log)
        {
            if (_initialized)
                return;
            _initialized = true;

            IntPtr ptrWaitAll = ResolveSafe(ICallWaitAllRequests);
            IntPtr ptrCmdReq7Inj = ResolveSafe(ICallCmdReq7Injected);
            IntPtr ptrCmdReq6Inj = ResolveSafe(ICallCmdReq6Injected);
            IntPtr ptrCmdReq4Inj = ResolveSafe(ICallCmdReq4Injected);
            IntPtr ptrCmdReq3Inj = ResolveSafe(ICallCmdReq3Injected);

            if (ptrCmdReq7Inj != IntPtr.Zero)
            {
                _cmdReq7Injected = Marshal.GetDelegateForFunctionPointer<CommandBufferRequestAsyncReadback7InjectedDelegate>(ptrCmdReq7Inj);
                SelectedBackend = "CommandBuffer.Internal_RequestAsyncReadback_7_Injected";
            }
            else if (ptrCmdReq6Inj != IntPtr.Zero)
            {
                _cmdReq6Injected = Marshal.GetDelegateForFunctionPointer<CommandBufferRequestAsyncReadback6InjectedDelegate>(ptrCmdReq6Inj);
                SelectedBackend = "CommandBuffer.Internal_RequestAsyncReadback_6_Injected";
            }

            log?.LogMessage(
                $"[That's Lit] NativeAsyncGpuReadback probe: " +
                $"WaitAllRequests=0x{ptrWaitAll.ToInt64():X}, " +
                $"CmdReq7Inj=0x{ptrCmdReq7Inj.ToInt64():X}, " +
                $"CmdReq6Inj=0x{ptrCmdReq6Inj.ToInt64():X}, " +
                $"CmdReq4Inj=0x{ptrCmdReq4Inj.ToInt64():X}, " +
                $"CmdReq3Inj=0x{ptrCmdReq3Inj.ToInt64():X}, " +
                $"selected={SelectedBackend}");
        }

        internal static void RequestRgba32(
            CommandBuffer cmd,
            Texture src,
            int mipIndex,
            Il2CppSystem.Action<AsyncGPUReadbackRequest> callback)
        {
            if (cmd == null)
                throw new ArgumentNullException(nameof(cmd));
            if (src == null)
                throw new ArgumentNullException(nameof(src));
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));

            IntPtr cmdPtr = cmd.m_Ptr;
            IntPtr texPtr = src.m_CachedPtr;
            IntPtr cbPtr = IL2CPP.Il2CppObjectBaseToPtr(callback);
            if (cmdPtr == IntPtr.Zero)
                throw new InvalidOperationException("CommandBuffer native pointer (m_Ptr) is null.");
            if (texPtr == IntPtr.Zero)
                throw new InvalidOperationException("Source texture native pointer (m_CachedPtr) is null.");
            if (cbPtr == IntPtr.Zero)
                throw new InvalidOperationException("Callback IL2CPP pointer is null.");

            cmd.Clear();
            if (_cmdReq7Injected != null)
            {
                GraphicsFormat dstFormat = GraphicsFormatUtility.GetGraphicsFormat(
                    TextureFormat.RGBA32,
                    QualitySettings.activeColorSpace == ColorSpace.Linear);
                _cmdReq7Injected(cmdPtr, texPtr, mipIndex, 0, src.width, 0, src.height, 0, 1, dstFormat, cbPtr, IntPtr.Zero);
            }
            else if (_cmdReq6Injected != null)
            {
                _cmdReq6Injected(cmdPtr, texPtr, mipIndex, 0, src.width, 0, src.height, 0, 1, cbPtr, IntPtr.Zero);
            }
            else
            {
                throw new NotSupportedException("No native CommandBuffer async readback icall is available.");
            }

            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Clear();
        }
    }
}
