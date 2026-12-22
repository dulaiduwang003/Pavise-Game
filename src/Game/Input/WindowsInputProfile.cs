using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class WindowsInputProfile
    {
        private const uint InputProcessor = 1;
        private const uint KeyboardLayout = 2;
        private const uint ActivateForSession = 0x20000000;
        private static readonly Guid InputProcessorProfiles = new Guid("33C53A50-F456-4884-B049-85FD643ECFED");
        private static readonly Guid KeyboardCategory = new Guid("34745C63-B2F0-4784-8B67-5E12C8701A31");

        [StructLayout(LayoutKind.Sequential)]
        private struct Profile
        {
            internal uint Type;
            internal ushort Language;
            internal Guid Service;
            internal Guid Id;
            internal Guid Category;
            internal IntPtr Substitute;
            internal uint Capabilities;
            internal IntPtr Layout;
            internal uint Flags;

            internal bool Represents(IntPtr layout)
            {
                return Type == KeyboardLayout ? Layout == layout
                    : Type == InputProcessor && Service != Guid.Empty && Id != Guid.Empty
                        && (Substitute == layout || Language == unchecked((ushort)layout.ToInt64()));
            }

            internal bool SameAs(Profile other)
            {
                return Type == other.Type && Language == other.Language && Service == other.Service
                    && Id == other.Id && Layout == other.Layout;
            }
        }

        [ComImport, Guid("71C6E74C-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITfInputProcessorProfileMgr
        {
            [PreserveSig]
            int ActivateProfile(uint type, ushort language, ref Guid service, ref Guid id, IntPtr layout, uint flags);

            // 未调用的槽位也必须保留，GetActiveProfile 位于接口末尾。
            void DeactivateProfile();
            void GetProfile();
            void EnumProfiles();
            void ReleaseInputProcessor();
            void RegisterProfile();
            void UnregisterProfile();

            [PreserveSig]
            int GetActiveProfile(ref Guid category, out Profile profile);
        }

        internal static Func<EnglishInputRestoreResult> CaptureRestore(IntPtr layout)
        {
            object profiles = null;
            try
            {
                profiles = Activator.CreateInstance(Type.GetTypeFromCLSID(InputProcessorProfiles));
                Guid category = KeyboardCategory;
                Profile previous;
                if (((ITfInputProcessorProfileMgr)profiles).GetActiveProfile(ref category, out previous) != 0 || !previous.Represents(layout))
                    return null;
                return () => Restore(previous);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (profiles != null) Marshal.ReleaseComObject(profiles);
            }
        }

        private static EnglishInputRestoreResult Restore(Profile previous)
        {
            object profiles = null;
            try
            {
                profiles = Activator.CreateInstance(Type.GetTypeFromCLSID(InputProcessorProfiles));
                var manager = (ITfInputProcessorProfileMgr)profiles;
                Guid category = KeyboardCategory;
                Profile current;
                if (manager.GetActiveProfile(ref category, out current) != 0) return EnglishInputRestoreResult.Pending;
                if (current.SameAs(previous)) return EnglishInputRestoreResult.Restored;
                if (current.Type != KeyboardLayout || current.Layout != GameInputLanguage.UsEnglishLayout)
                    return EnglishInputRestoreResult.Skipped;

                IntPtr layout = previous.Type == KeyboardLayout ? previous.Layout : IntPtr.Zero;
                if (manager.ActivateProfile(previous.Type, previous.Language, ref previous.Service, ref previous.Id, layout, ActivateForSession) == 0
                    && manager.GetActiveProfile(ref category, out current) == 0 && current.SameAs(previous))
                    return EnglishInputRestoreResult.Restored;
                return EnglishInputRestoreResult.Pending;
            }
            finally
            {
                if (profiles != null) Marshal.ReleaseComObject(profiles);
            }
        }
    }
}
