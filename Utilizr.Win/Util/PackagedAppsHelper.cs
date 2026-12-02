// PackagedAppsInterop.cs
// Raw WinRT (combase) interop for Windows.Management.Deployment.PackageManager.
// No WinRT projection / Windows SDK TFM required: just P/Invoke + manual vtable calls.
// Works on .NET Framework 4.5.1+ and modern .NET (Windows only). x86 and x64.
//
// Calls the same WinRT APIs as the Powershell command we used previously:
//   PackageManager.FindPackages()          (all users, requires elevation)
//   Package.IsFramework / IsOptional / IsBundle / SignatureKind / Id.FullName
//   PackageManager.FindUsers(fullName)     -> UserSecurityId, InstallState

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Utilizr.Win32.Combase;
using Utilizr.Win32.Kernel32;

namespace Utilizr.Win.Util
{
    public sealed class PackageUser
    {
        public string Sid { get; set; }
        public int InstallState { get; set; }
    }

    public sealed class PackagedApp
    {
        public string FullName { get; set; }
        public string InstallLocation { get; set; }
        public List<PackageUser> Users { get; } = new List<PackageUser>();
    }

    public static class PackagedAppsHelper
    {
        static readonly Guid IID_IPackageManager = new Guid("9A7D4B65-5E8F-4FC7-A2E5-7F6925CB8B53");
        static readonly Guid IID_IPackage = new Guid("163C792F-BD75-413C-BF23-B1FE7B95D825");
        static readonly Guid IID_IPackage2 = new Guid("A6612FB6-7688-4ACE-95FB-359538E7AA01");
        static readonly Guid IID_IPackage4 = new Guid("65AED1AE-B95B-450C-882B-6255187F397E");
        static readonly Guid IID_IPackageId = new Guid("1ADB665E-37C7-4790-9980-DD7AE74E8BB2");
        static readonly Guid IID_IPackageUserInformation = new Guid("F6383423-FA09-4CBC-9055-15CA275E2E7E");

        // ---------------------------------------------------------- vtable slots
        // 0-2 = IUnknown, 3-5 = IInspectable, first interface method = 6.
        const int SLOT_QueryInterface = 0;
        const int SLOT_Release = 2;

        // IPackageManager (FindPackages is declared after the 5 *Async methods;
        // FindUsers after FindPackagesByUserSecurityId / ByNamePublisher / ByUserSecurityIdNamePublisher)
        const int SLOT_PM_FindPackages = 11;
        const int SLOT_PM_FindUsers = 15;

        // IIterable<T> / IIterator<T>
        const int SLOT_Iterable_First = 6;
        const int SLOT_Iterator_Current = 6;
        const int SLOT_Iterator_HasCurrent = 7;
        const int SLOT_Iterator_MoveNext = 8;

        // IPackage
        const int SLOT_Package_Id = 6;
        const int SLOT_Package_IsFramework = 8;
        // IPackage2
        const int SLOT_Package2_IsBundle = 11;
        // IPackage4
        const int SLOT_Package4_SignatureKind = 6;
        const int SLOT_Package4_IsOptional = 7;
        // IPackageId
        const int SLOT_PackageId_FullName = 12;
        // IPackageUserInformation
        const int SLOT_User_UserSecurityId = 6;
        const int SLOT_User_InstallState = 7;

        const int PackageSignatureKind_System = 4;

        const int PackageSignatureKind_Store = 3;

        const int RO_INIT_MULTITHREADED = 1;

        // ------------------------------------------------------------- P/Invoke
        //[DllImport("combase.dll")]
        //static extern int RoInitialize(int initType);

        //[DllImport("combase.dll")]
        //static extern void RoUninitialize();

        //[DllImport("combase.dll")]
        //static extern int RoActivateInstance(IntPtr activatableClassId, out IntPtr instance);

        //[DllImport("combase.dll", CharSet = CharSet.Unicode)]
        //static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

        //[DllImport("combase.dll")]
        //static extern int WindowsDeleteString(IntPtr hstring);

        //[DllImport("combase.dll")]
        //static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

        //[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        //public static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, StringBuilder path);

        delegate int QueryInterfaceFn(IntPtr self, ref Guid iid, out IntPtr result);
        delegate uint ReleaseFn(IntPtr self);
        delegate int GetObjectFn(IntPtr self, out IntPtr result);
        delegate int GetBoolFn(IntPtr self, out byte result);        // WinRT boolean = 1 byte
        delegate int GetInt32Fn(IntPtr self, out int result);        // enums
        delegate int GetStringFn(IntPtr self, out IntPtr hstring);
        delegate int StringToObjectFn(IntPtr self, IntPtr hstring, out IntPtr result);

        sealed class ComPtr : IDisposable
        {
            public IntPtr Ptr { get; private set; }

            public ComPtr(IntPtr p) { Ptr = p; }

            public T Fn<T>(int slot) where T : class
            {
                IntPtr vtbl = Marshal.ReadIntPtr(Ptr);
                IntPtr fn = Marshal.ReadIntPtr(vtbl, slot * IntPtr.Size);
                return Marshal.GetDelegateForFunctionPointer(fn, typeof(T)) as T;
            }

            public ComPtr As(Guid iid)
            {
                Check(Fn<QueryInterfaceFn>(SLOT_QueryInterface)(Ptr, ref iid, out IntPtr result));
                return new ComPtr(result);
            }

            public void Dispose()
            {
                if (Ptr != IntPtr.Zero)
                {
                    Fn<ReleaseFn>(SLOT_Release)(Ptr);
                    Ptr = IntPtr.Zero;
                }
            }
        }

        static void Check(int hr)
        {
            if (hr < 0) throw new COMException("WinRT call failed", hr);
        }

        static ComPtr GetObject(ComPtr o, int slot)
        {
            Check(o.Fn<GetObjectFn>(slot)(o.Ptr, out IntPtr r));
            return new ComPtr(r);
        }

        static bool GetBool(ComPtr o, int slot)
        {
            Check(o.Fn<GetBoolFn>(slot)(o.Ptr, out byte b));
            return b != 0;
        }

        static int GetInt32(ComPtr o, int slot)
        {
            Check(o.Fn<GetInt32Fn>(slot)(o.Ptr, out int v));
            return v;
        }

        static string GetString(ComPtr o, int slot)
        {
            Check(o.Fn<GetStringFn>(slot)(o.Ptr, out IntPtr h));
            return TakeHString(h);
        }

        static string TakeHString(IntPtr h)
        {
            if (h == IntPtr.Zero) return string.Empty;
            try
            {
                IntPtr buf = Combase.WindowsGetStringRawBuffer(h, out uint len);
                return Marshal.PtrToStringUni(buf, (int)len);
            }
            finally { Combase.WindowsDeleteString(h); }
        }

        // IIterable<T> -> sequence of owned ComPtr (caller disposes each item).
        static IEnumerable<ComPtr> Iterate(ComPtr iterable)
        {
            using (var it = GetObject(iterable, SLOT_Iterable_First))
            {
                bool has = GetBool(it, SLOT_Iterator_HasCurrent);
                while (has)
                {
                    yield return GetObject(it, SLOT_Iterator_Current);
                    has = GetBool(it, SLOT_Iterator_MoveNext);
                }
            }
        }

        static ComPtr CreatePackageManager()
        {
            const string cls = "Windows.Management.Deployment.PackageManager";
            Check(Combase.WindowsCreateString(cls, cls.Length, out IntPtr hClass));
            try
            {
                Check(Combase.RoActivateInstance(hClass, out IntPtr inspectable));
                using (var insp = new ComPtr(inspectable))
                    return insp.As(IID_IPackageManager);
            }
            finally { Combase.WindowsDeleteString(hClass); }
        }

        static string GetInstallPath(string fullName)
        {
            // Win32 stand-in for Package.InstalledPath (see notes). Returns "" on failure.
            uint len = 0;
            int rc = 0;

            rc = Kernel32.GetPackagePathByFullName(fullName, ref len, null);
            if (rc != 122 /*ERROR_INSUFFICIENT_BUFFER*/ || len == 0) return string.Empty;
            var sb = new StringBuilder((int)len);
            rc = Kernel32.GetPackagePathByFullName(fullName, ref len, sb);
            return rc == 0 ? sb.ToString() : string.Empty;
        }

        /// <summary>
        /// Enumerates packages for ALL users. The process must be elevated.
        /// </summary>
        public static List<PackagedApp> GetPackagedApps()
        {
            var results = new List<PackagedApp>();

            // S_OK / S_FALSE => we own a ref and must balance it. RPC_E_CHANGED_MODE (thread already
            // STA) is fine: WinRT is usable either way, we just must not call RoUninitialize.
            bool initialised = Combase.RoInitialize(RO_INIT_MULTITHREADED) >= 0;
            try
            {
                using (var pm = CreatePackageManager())
                {
                    using (var packages = GetObject(pm, SLOT_PM_FindPackages))
                    {
                        foreach (var rawPkg in Iterate(packages))
                        {
                            using (rawPkg)
                            {
                                try
                                {
                                    var app = TryBuildApp(pm, rawPkg);
                                    if (app != null && results.Any(a => a.FullName == app.FullName) == false)
                                        results.Add(app);
                                }
                                catch (COMException) { /* skip packages that fail to resolve */ }
                            }
                        }
                    }
                }
            }
            finally
            {
                if (initialised) Combase.RoUninitialize();
            }
            return results;
        }

        class InstllPathDataWrapper
        {
            public string _data;

            public InstllPathDataWrapper()
            {
                _data = string.Empty;
            }

            public InstllPathDataWrapper(string s)
            {
                _data = s;
            }
        }

        static PackagedApp? TryBuildApp(ComPtr pm, ComPtr rawPkg)
        {
            using (var pkg = rawPkg.As(IID_IPackage))
            {
                if (GetBool(pkg, SLOT_Package_IsFramework)) return null;

                using (var pkg4 = pkg.As(IID_IPackage4))
                {
                    using (var pkg2 = pkg.As(IID_IPackage2))
                        if (GetBool(pkg2, SLOT_Package2_IsBundle)) return null;

                    if (GetInt32(pkg4, SLOT_Package4_SignatureKind) != PackageSignatureKind_Store) return null;
                }

                var app = new PackagedApp();
                using (var id = GetObject(pkg, SLOT_Package_Id))
                {
                    using (var idi = id.As(IID_IPackageId))
                        app.FullName = GetString(idi, SLOT_PackageId_FullName);
                }

                app.InstallLocation = Info.User.RunAsImpersonated(() => new InstllPathDataWrapper(GetInstallPath(app!.FullName!)))._data;

                Check(Combase.WindowsCreateString(app.FullName, app.FullName.Length, out IntPtr hFull));
                try
                {
                    Check(pm.Fn<StringToObjectFn>(SLOT_PM_FindUsers)(pm.Ptr, hFull, out IntPtr usersPtr));
                    using (var users = new ComPtr(usersPtr))
                    {
                        foreach (var rawUser in Iterate(users))
                        {
                            using (rawUser)
                            using (var user = rawUser.As(IID_IPackageUserInformation))
                            {
                                app.Users.Add(new PackageUser
                                {
                                    Sid = GetString(user, SLOT_User_UserSecurityId),
                                    InstallState = GetInt32(user, SLOT_User_InstallState)
                                });
                            }
                        }
                    }
                }
                finally { Combase.WindowsDeleteString(hFull); }

                return app;
            }
        }
    }
}
