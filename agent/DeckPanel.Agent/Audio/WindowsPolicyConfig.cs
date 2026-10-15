using System.Runtime.InteropServices;

namespace DeckPanel.Agent.Audio;

public enum ERole
{
    eConsole = 0,
    eMultimedia = 1,
    eCommunications = 2,
}

[ComImport]
[Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
    [PreserveSig] int GetDeviceFormat([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [In] bool bDefault, out IntPtr ppFormat);
    [PreserveSig] int ResetDeviceFormat([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
    [PreserveSig] int SetDeviceFormat([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr pMixFormat);
    [PreserveSig] int GetProcessingPeriod([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [In] bool bDefault, out IntPtr pPeriod);
    [PreserveSig] int SetProcessingPeriod([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pProcessingPeriod);
    [PreserveSig] int GetShareMode([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pDeviceShareMode);
    [PreserveSig] int SetShareMode([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pDeviceShareMode);
    [PreserveSig] int GetPropertyValue([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [In] IntPtr pKey, IntPtr pPropVariant);
    [PreserveSig] int SetPropertyValue([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [In] IntPtr pKey, IntPtr pPropVariant);
    [PreserveSig] int SetDefaultEndpoint([In, MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, [In] ERole eRole);
    [PreserveSig] int SetEndpointVisibility([In, MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [In] bool bVisible);
}

[ComImport]
[Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
internal class CPolicyConfigClient1 { }

[ComImport]
[Guid("870c9978-4442-4107-9af0-81349784c5f8")]
internal class CPolicyConfigClient2 { }

public static class WindowsPolicyConfig
{
    public static bool SetDefaultEndpoint(string deviceId, ERole role = ERole.eConsole)
    {
        try
        {
            IPolicyConfig? config = null;
            try
            {
                config = (IPolicyConfig)new CPolicyConfigClient1();
            }
            catch
            {
                try { config = (IPolicyConfig)new CPolicyConfigClient2(); }
                catch { return false; }
            }

            if (config is null) return false;

            int hr = config.SetDefaultEndpoint(deviceId, role);
            return hr == 0;
        }
        catch
        {
            return false;
        }
    }
}
