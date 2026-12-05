namespace TrigunAeroOS.Domain.Users;

/// <summary>
/// Application roles from IAM-002. These are Proposed in the blueprint and need owner approval;
/// the permissions each role grants arrive with Phase 3.
/// </summary>
public enum UserRole
{
    Viewer = 0,
    Analyst = 1,
    Planner = 2,
    Operator = 3,
    Administrator = 4,
}
