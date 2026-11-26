namespace FleetMonitor.Api.Modules.Access;

// Identity role names. Exactly one per user.
public static class Roles
{
    public const string Viewer = "Viewer";
    public const string Operator = "Operator";
    public const string Admin = "Admin";

    public static readonly string[] All = [Viewer, Operator, Admin];
}
