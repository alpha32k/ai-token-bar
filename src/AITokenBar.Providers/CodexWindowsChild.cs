using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AITokenBar.Providers;

internal static class CodexWindowsChild
{
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateNoWindow = 0x08000000;
    private const uint StartUseStandardHandles = 0x00000100;
    private const int HandleListAttribute = 0x00020002;

    internal static Process Start(string executable, string arguments, string environmentBlock,
        AnonymousPipeServerStream requests, AnonymousPipeServerStream responses, AnonymousPipeServerStream errors)
    {
        nuint attributeBytes = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref attributeBytes);
        if (attributeBytes == 0)
            throw LastError();

        var attributes = Marshal.AllocHGlobal(checked((int)attributeBytes));
        nint handles = 0;
        nint environment = 0;
        var initialized = false;
        try
        {
            handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
            environment = Marshal.StringToHGlobalUni(environmentBlock);
            if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref attributeBytes))
                throw LastError();
            initialized = true;
            var stdin = requests.ClientSafePipeHandle.DangerousGetHandle();
            var stdout = responses.ClientSafePipeHandle.DangerousGetHandle();
            var stderr = errors.ClientSafePipeHandle.DangerousGetHandle();
            Marshal.WriteIntPtr(handles, stdin);
            Marshal.WriteIntPtr(handles, IntPtr.Size, stdout);
            Marshal.WriteIntPtr(handles, 2 * IntPtr.Size, stderr);
            if (!UpdateProcThreadAttribute(attributes, 0, HandleListAttribute, handles, (nuint)(3 * IntPtr.Size), 0, 0))
                throw LastError();

            var startup = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    Size = (uint)Marshal.SizeOf<StartupInfoEx>(),
                    Flags = StartUseStandardHandles,
                    StandardInput = stdin,
                    StandardOutput = stdout,
                    StandardError = stderr
                },
                Attributes = attributes
            };
            var commandLine = new StringBuilder($"\"{executable}\" {arguments}");
            if (!CreateProcess(executable, commandLine, 0, 0, true,
                CreateSuspended | CreateUnicodeEnvironment | ExtendedStartupInfoPresent | CreateNoWindow,
                environment, Environment.SystemDirectory, ref startup, out var information))
                throw LastError();

            using var processHandle = new SafeFileHandle(information.Process, ownsHandle: true);
            using var threadHandle = new SafeFileHandle(information.Thread, ownsHandle: true);
            Process? process = null;
            try
            {
                requests.DisposeLocalCopyOfClientHandle();
                responses.DisposeLocalCopyOfClientHandle();
                errors.DisposeLocalCopyOfClientHandle();
                process = Process.GetProcessById(checked((int)information.ProcessId));
                _ = process.SafeHandle;
                if (ResumeThread(threadHandle) == uint.MaxValue)
                    throw LastError();
                return process;
            }
            catch
            {
                _ = TerminateProcess(processHandle, 1);
                process?.Dispose();
                throw;
            }
        }
        finally
        {
            if (initialized)
                DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(environment);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static Win32Exception LastError() => new(Marshal.GetLastPInvokeError());

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public uint Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, Width, Height, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedBytes;
        public nint ReservedPointer, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public nint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(nint attributes, int count, uint flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(nint attributes, uint flags, nuint attribute,
        nint value, nuint size, nint previousValue, nint returnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint attributes);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string executable, StringBuilder commandLine, nint processAttributes,
        nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags,
        nint environment, string directory, ref StartupInfoEx startup, out ProcessInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(SafeFileHandle thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeFileHandle process, uint exitCode);
}
