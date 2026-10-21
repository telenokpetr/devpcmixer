using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DeckPanel.Core.Models;

[SupportedOSPlatform("windows")]
public static class ScreensaverPipeSecurity
{
    public static NamedPipeServerStream CreateServer(string name)
    {
        using var identity=WindowsIdentity.GetCurrent();
        var user=identity.User ?? throw new UnauthorizedAccessException("Current user SID unavailable");
        var security=new PipeSecurity();
        security.SetAccessRuleProtection(true,false);
        security.SetOwner(user);
        // User SID is stable across UAC elevation; Identity.Owner may be Administrators.
        security.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.FullControl,AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name,PipeDirection.Out,9,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,0,0,security);
    }

    public static void ValidateServer(NamedPipeClientStream pipe)
    {
        using var identity=WindowsIdentity.GetCurrent();
        if(identity.User is null || !identity.User.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
            throw new UnauthorizedAccessException("Screensaver pipe belongs to a different user");
    }
}
