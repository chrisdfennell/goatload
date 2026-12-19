using System.Security.Principal;

namespace Goatload.Core.Ipc;

public static class PipeNames
{
    public static string ForCurrentUser() => "Goatload-" + WindowsIdentity.GetCurrent().User!.Value + AppPaths.InstanceSuffix;
}
