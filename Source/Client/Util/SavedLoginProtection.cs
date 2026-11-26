using System;
using System.Runtime.InteropServices;
using Multiplayer.Common.Accounts.Client;

namespace Multiplayer.Client.Util
{
    /// <summary>
    /// How MpSavedLogins.xml is protected on this computer. On Windows the passwords and device keys are encrypted with
    /// DPAPI for the current user. On Linux and macOS they stay readable text, and the file is made readable by its
    /// owner only (mode 600).
    /// </summary>
    public static class SavedLoginProtection
    {
        public static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        /// <summary>The DPAPI protector on Windows, null elsewhere.</summary>
        public static ISecretProtector Protector => IsWindows ? new DpapiProtector() : null;

        /// <summary>The mode 600 hook on Linux and macOS, null on Windows.</summary>
        public static Action<string> RestrictToOwner => IsWindows ? null : UnixOwnerOnly.Restrict;
    }

    /// <summary>
    /// Windows DPAPI with CurrentUser scope, through crypt32.dll, so the client needs no System.Security.dll. Only this
    /// Windows user on this computer can decrypt what it encrypts.
    /// </summary>
    public sealed class DpapiProtector : ISecretProtector
    {
        public const string DpapiTag = "dpapi1";

        // Mixed into every value, so another program that calls CryptUnprotectData without it cannot read the values.
        private static readonly byte[] Entropy = System.Text.Encoding.UTF8.GetBytes("Multiplayer.MpSavedLogins.v1");

        private const int CryptProtectUiForbidden = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob dataIn, string description, ref DataBlob entropy,
            IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
            IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr mem);

        public string Tag => DpapiTag;

        public byte[] Protect(byte[] data) => Run(data, protect: true);

        public byte[] Unprotect(byte[] data) => Run(data, protect: false);

        // Null on any failure: a missing DLL off Windows, a value of another user or another PC, a damaged value.
        private static byte[] Run(byte[] data, bool protect)
        {
            var input = new DataBlob();
            var entropy = new DataBlob();
            var output = new DataBlob();
            try
            {
                input = Alloc(data);
                entropy = Alloc(Entropy);
                var ok = protect
                    ? CryptProtectData(ref input, "", ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, ref output);
                if (!ok || output.pbData == IntPtr.Zero || output.cbData < 0) return null;

                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                Free(input);
                Free(entropy);
                if (output.pbData != IntPtr.Zero)
                {
                    try
                    {
                        Zero(output);
                        LocalFree(output.pbData);
                    }
                    catch (Exception)
                    {
                        // Nothing more to do with memory the system gave.
                    }
                }
            }
        }

        private static DataBlob Alloc(byte[] data)
        {
            var blob = new DataBlob { cbData = data.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
            Marshal.Copy(data, 0, blob.pbData, data.Length);
            return blob;
        }

        private static void Free(DataBlob blob)
        {
            if (blob.pbData == IntPtr.Zero) return;
            Zero(blob);
            Marshal.FreeHGlobal(blob.pbData);
        }

        private static void Zero(DataBlob blob)
        {
            for (var i = 0; i < blob.cbData; i++)
                Marshal.WriteByte(blob.pbData, i, 0);
        }
    }

    /// <summary>chmod 600 through libc, for Mono on Linux and macOS.</summary>
    public static class UnixOwnerOnly
    {
        private const uint OwnerReadWrite = 0x180; // octal 600

        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int ChmodLibc(string path, uint mode);

        [DllImport("libc.so.6", EntryPoint = "chmod", SetLastError = true)]
        private static extern int ChmodGlibc(string path, uint mode);

        [DllImport("/usr/lib/libSystem.dylib", EntryPoint = "chmod", SetLastError = true)]
        private static extern int ChmodMac(string path, uint mode);

        /// <summary>Set by the client to report a failed chmod. It gets no path and no file contents.</summary>
        public static Action failed;

        /// <summary>
        /// Makes the file readable and writable by its owner only. A failure is reported once and does not stop the
        /// write: the saved logins then keep the folder's usual mode, as before this check.
        /// </summary>
        public static void Restrict(string path)
        {
            if (TryChmod(path)) return;
            var report = failed;
            failed = null;
            try { report?.Invoke(); }
            catch (Exception) { /* a failing report changes nothing */ }
        }

        public static bool TryChmod(string path)
        {
            // "libc" resolves through Mono's library map. The other two name the library of glibc Linux and of macOS.
            // A library that loads decides: its chmod's answer is the result.
            foreach (var chmod in new Func<string, uint, int>[] { ChmodLibc, ChmodGlibc, ChmodMac })
            {
                try
                {
                    return chmod(path, OwnerReadWrite) == 0;
                }
                catch (Exception)
                {
                    // This library is not here: try the next.
                }
            }

            return false;
        }
    }
}
