using System.Diagnostics;
using System.Runtime.InteropServices;
using ValuesWidget;

// The Widgets Board starts this exe with -RegisterProcessAsComServer (see Package.appxmanifest).
// Started any other way (Start menu), it just opens the web app.
WinRT.ComWrappersSupport.InitializeComWrappers();

if (args.Length > 0 && args[0] == "-RegisterProcessAsComServer")
{
    Log.Write("Provider process started");
    int hr = NativeCom.CoRegisterClassObject(
        typeof(WidgetProvider).GUID,
        new WidgetProviderFactory<WidgetProvider>(),
        NativeCom.CLSCTX_LOCAL_SERVER,
        NativeCom.REGCLS_MULTIPLEUSE,
        out uint cookie);
    if (hr < 0)
    {
        Log.Write($"CoRegisterClassObject failed 0x{hr:X8}");
        Marshal.ThrowExceptionForHR(hr);
    }
    // Stay alive until the last widget is removed from the board.
    WidgetProvider.EmptyWidgetListEvent.WaitOne();
    NativeCom.CoRevokeClassObject(cookie);
    Log.Write("Provider process exiting");
}
else
{
    Process.Start(new ProcessStartInfo(TrackerStore.WebUrl) { UseShellExecute = true });
}

internal static class NativeCom
{
    public const uint CLSCTX_LOCAL_SERVER = 0x4;
    public const uint REGCLS_MULTIPLEUSE = 0x1;

    [DllImport("ole32.dll")]
    public static extern int CoRegisterClassObject(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rclsid,
        [MarshalAs(UnmanagedType.IUnknown)] object pUnk,
        uint dwClsContext,
        uint flags,
        out uint lpdwRegister);

    [DllImport("ole32.dll")]
    public static extern int CoRevokeClassObject(uint dwRegister);
}
