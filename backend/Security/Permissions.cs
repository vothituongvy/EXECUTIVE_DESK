namespace ExecutiveDesk.Api.Security;

/// <summary>Phạm vi dữ liệu, sắp xếp từ hẹp đến rộng. So sánh bằng toán tử &gt;=.</summary>
public enum DataScope
{
    None = 0,
    Own = 1,
    Assigned = 2,
    Department = 3,
    Organization = 4
}

/// <summary>
/// Một quyền dạng <c>[!]module.action[:scope]</c>.
/// Không ghi scope = organization. Tiền tố "!" là quyền từ chối (deny) – luôn thắng mọi quyền cho phép.
/// </summary>
public readonly record struct Grant(string Module, string Action, DataScope Scope, bool Deny)
{
    public string Key => $"{Module}.{Action}";

    public static bool TryParse(string? raw, out Grant grant)
    {
        grant = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var text = raw.Trim().ToLowerInvariant();
        var deny = text.StartsWith('!');
        if (deny) text = text[1..];

        var parts = text.Split(':');
        if (parts.Length > 2) return false;
        var scope = DataScope.Organization;
        if (parts.Length == 2 && !TryParseScope(parts[1], out scope)) return false;

        var keyParts = parts[0].Split('.');
        if (keyParts.Length != 2 || !PermissionCatalog.IsModule(keyParts[0]) || !PermissionCatalog.IsAction(keyParts[1]))
            return false;

        grant = new Grant(keyParts[0], keyParts[1], scope, deny);
        return true;
    }

    public static bool TryParseScope(string value, out DataScope scope)
    {
        scope = value switch
        {
            "own" => DataScope.Own,
            "assigned" => DataScope.Assigned,
            "department" => DataScope.Department,
            "organization" => DataScope.Organization,
            _ => DataScope.None
        };
        return scope != DataScope.None;
    }

    public static string ScopeName(DataScope scope) => scope switch
    {
        DataScope.Own => "own",
        DataScope.Assigned => "assigned",
        DataScope.Department => "department",
        DataScope.Organization => "organization",
        _ => "none"
    };

    public override string ToString() =>
        $"{(Deny ? "!" : "")}{Key}{(Scope == DataScope.Organization ? "" : ":" + ScopeName(Scope))}";
}

public static class PermissionCatalog
{
    /// <summary>Phân hệ quản trị: cấu hình tổ chức, không chứa dữ liệu nghiệp vụ.</summary>
    public static readonly string[] AdminModules = ["members", "departments", "roles", "audit", "delegations", "settings"];

    /// <summary>Phân hệ nghiệp vụ hằng ngày.</summary>
    public static readonly string[] BusinessModules =
    [
        "dashboard", "tasks", "calendar", "meetings", "documents", "approvals", "decisions",
        "reports", "partners", "trips", "communications", "handover", "notifications", "ai"
    ];

    public static readonly string[] Actions =
        ["view", "create", "update", "delete", "assign", "approve", "reject", "export", "share", "manage", "archive", "restore"];

    public static bool IsModule(string module) =>
        AdminModules.Contains(module) || BusinessModules.Contains(module);

    public static bool IsAction(string action) => Actions.Contains(action);

    /// <summary>Quyền hợp lệ để đưa vào role tùy chỉnh. Không bao giờ chấp nhận "*" hay quyền cấp nền tảng.</summary>
    public static bool AllowsCustomRole(string permission) => Grant.TryParse(permission, out _);

    /// <summary>Chỉ quyền nghiệp vụ mới được ủy quyền tạm thời; không ủy quyền quyền quản trị.</summary>
    public static bool IsDelegatable(Grant grant) => !grant.Deny && BusinessModules.Contains(grant.Module);

    public static string[] Normalize(IEnumerable<string> permissions) =>
        permissions
            .Select(p => Grant.TryParse(p, out var g) ? g.ToString() : null)
            .Where(p => p is not null)
            .Select(p => p!)
            .Distinct()
            .ToArray();

    /// <summary>
    /// Quyền nền tảng mọi thành viên (không phải khách) đều có, để không ai đăng nhập vào một màn hình trống:
    /// xem/cập nhật việc của mình, xem lịch họp được mời, gửi đề xuất phê duyệt, xem ủy quyền của mình.
    /// </summary>
    public static readonly string[] MemberBaseline =
    [
        "dashboard.view:own",
        "tasks.view:assigned", "tasks.update:assigned", "tasks.create:own",
        "meetings.view:assigned",
        "calendar.view:own",
        "approvals.view:own", "approvals.create:own",
        "notifications.view:own",
        "delegations.view:own",
        // Trợ lý nội bộ chỉ trả dữ liệu người dùng được xem, nên mở cho mọi thành viên.
        "ai.view"
    ];
}

/// <summary>Tập quyền hiệu lực của một người trong một tổ chức (đã gộp role + ủy quyền, áp dụng deny).</summary>
public sealed class EffectivePermissions
{
    private readonly Dictionary<string, DataScope> _allow = new();
    private readonly HashSet<string> _deny = new();

    public EffectivePermissions(IEnumerable<string> grants)
    {
        foreach (var raw in grants)
        {
            if (!Grant.TryParse(raw, out var grant)) continue;
            if (grant.Deny)
            {
                _deny.Add(grant.Key);
                continue;
            }
            if (!_allow.TryGetValue(grant.Key, out var current) || grant.Scope > current)
                _allow[grant.Key] = grant.Scope;
        }
    }

    /// <summary>Phạm vi rộng nhất của quyền; deny luôn trả về None.</summary>
    public DataScope ScopeOf(string key) =>
        _deny.Contains(key) ? DataScope.None : _allow.GetValueOrDefault(key, DataScope.None);

    public bool Has(string key, DataScope atLeast = DataScope.Own) => ScopeOf(key) >= atLeast;

    /// <summary>Người này có "bao" được quyền <paramref name="grant"/> không (cùng khóa, phạm vi ≥).</summary>
    public bool Covers(Grant grant) => !grant.Deny && ScopeOf(grant.Key) >= grant.Scope;

    public bool CoversAll(IEnumerable<string> permissions) =>
        permissions.All(p => Grant.TryParse(p, out var g) && (g.Deny || Covers(g)));

    /// <summary>Danh sách quyền gọn (mỗi khóa một phạm vi rộng nhất) để trả cho client.</summary>
    public string[] ToList() =>
        _allow
            .Where(kv => !_deny.Contains(kv.Key))
            .Select(kv => kv.Value == DataScope.Organization ? kv.Key : $"{kv.Key}:{Grant.ScopeName(kv.Value)}")
            .OrderBy(x => x)
            .ToArray();
}

public static class RoleKeys
{
    public const string Owner = "owner";
    public const string OrgAdmin = "org_admin";
    public const string OrgAuditor = "org_auditor";
    public const string DeptAdmin = "dept_admin";
    public const string DeptManager = "dept_manager";
    public const string TeamLeader = "team_leader";
    public const string Ceo = "ceo";
    public const string Deputy = "deputy_director";
    public const string Assistant = "executive_assistant";
    public const string Secretary = "secretary";
    public const string Specialist = "specialist";
    public const string Employee = "employee";
    public const string Guest = "guest";
}

public static class DefaultRoles
{
    private static readonly string[] OrgAdministration =
    [
        "dashboard.view",
        "members.view", "members.create", "members.update", "members.manage",
        "departments.view", "departments.create", "departments.update", "departments.delete",
        "roles.view", "roles.create", "roles.update", "roles.delete", "roles.manage",
        "audit.view", "delegations.view", "delegations.manage", "settings.view", "settings.manage"
    ];

    /// <summary>Owner thường cũng là người dùng chính ở tổ chức nhỏ: có toàn quyền nghiệp vụ trong tổ chức.</summary>
    public static readonly string[] OwnerBusiness =
    [
        "dashboard.view",
        "tasks.view", "tasks.create", "tasks.update", "tasks.assign", "tasks.delete",
        "meetings.view", "meetings.create", "meetings.update", "meetings.delete",
        "approvals.view", "approvals.create", "approvals.approve", "approvals.reject",
        "decisions.view", "decisions.create",
        "documents.view", "documents.create", "documents.update", "documents.delete",
        "reports.view", "reports.export",
        "calendar.view", "calendar.manage", "ai.view"
    ];

    public static string[] OwnerPermissions => [.. OrgAdministration, "members.delete", "settings.delete", .. OwnerBusiness];

    public static DeskRole[] Create(string organizationId) =>
    [
        // ── Quản trị tổ chức: cấu hình, KHÔNG mặc định đọc dữ liệu nghiệp vụ ──
        Role(organizationId, RoleKeys.Owner, "Organization Owner", "organization",
            "Chủ sở hữu tổ chức: toàn quyền cấu hình, chỉ định quản trị viên và toàn quyền nghiệp vụ trong tổ chức.",
            OwnerPermissions),
        Role(organizationId, RoleKeys.OrgAdmin, "Organization Admin", "organization",
            "Quản lý thành viên, phòng ban, vai trò, quy trình và cấu hình của tổ chức.",
            OrgAdministration),
        Role(organizationId, RoleKeys.OrgAuditor, "Organization Auditor", "organization",
            "Chỉ đọc nhật ký hoạt động, lịch sử phân quyền và ủy quyền.",
            ["audit.view", "audit.export", "delegations.view", "roles.view", "members.view"]),

        // ── Cấp phòng ban ──
        Role(organizationId, RoleKeys.DeptAdmin, "Department Admin", "department",
            "Quản lý danh sách thành viên trong phòng ban của mình (mời, cập nhật chức danh).",
            ["dashboard.view:department", "members.view:department", "members.create:department", "members.update:department"]),
        Role(organizationId, RoleKeys.DeptManager, "Department Manager", "department",
            "Trưởng phòng: lập kế hoạch, giao việc, duyệt đề xuất và theo dõi kết quả phòng ban.",
            ["dashboard.view:department", "members.view:department",
             "tasks.view:department", "tasks.create:department", "tasks.update:department", "tasks.assign:department", "tasks.delete:department",
             "meetings.view:department", "meetings.create:department", "meetings.update:department",
             "approvals.view:department", "approvals.approve:department", "approvals.reject:department",
             "documents.view:department", "documents.create:department", "documents.update:department",
             "decisions.view:department", "decisions.create:department",
             "reports.view:department", "reports.export:department"]),
        Role(organizationId, RoleKeys.TeamLeader, "Team Leader", "department",
            "Trưởng nhóm: phân công và theo dõi tiến độ trong phòng ban.",
            ["tasks.view:department", "tasks.create:department", "tasks.update:department", "tasks.assign:department",
             "meetings.view:department", "meetings.create:department", "reports.view:department"]),

        // ── Nghiệp vụ ──
        Role(organizationId, RoleKeys.Ceo, "CEO / Director", "business",
            "Điều hành tổ chức: giao việc, phê duyệt, ra quyết định, xem báo cáo toàn tổ chức.",
            ["dashboard.view",
             "tasks.view", "tasks.create", "tasks.update", "tasks.assign",
             "meetings.view", "meetings.create", "meetings.update",
             "approvals.view", "approvals.approve", "approvals.reject",
             "decisions.view", "decisions.create", "documents.view", "documents.create", "documents.update",
             "reports.view", "reports.export",
             "partners.view", "trips.view", "calendar.view:own", "calendar.manage:own", "ai.view"]),
        Role(organizationId, RoleKeys.Deputy, "Deputy Director", "business",
            "Phó giám đốc: điều hành các phòng ban phụ trách; duyệt thay khi được ủy quyền.",
            ["dashboard.view:department",
             "tasks.view:department", "tasks.create:department", "tasks.update:department", "tasks.assign:department",
             "meetings.view", "meetings.create:department",
             "approvals.view:department", "approvals.approve:department", "approvals.reject:department",
             "decisions.view:department", "decisions.create:department",
             "documents.view:department", "documents.create:department", "reports.view:department"]),
        Role(organizationId, RoleKeys.Assistant, "Executive Assistant", "business",
            "Trợ lý điều hành: quản lý lịch, chuyển chỉ đạo thành việc, theo dõi cam kết của lãnh đạo mình hỗ trợ.",
            ["dashboard.view:assigned",
             "tasks.view:assigned", "tasks.create:assigned", "tasks.update:assigned", "tasks.assign",
             "meetings.view:assigned", "meetings.create:assigned", "meetings.update:assigned",
             "calendar.view:assigned", "calendar.manage:assigned",
             "approvals.view:assigned", "decisions.view:assigned",
             "documents.view:assigned", "reports.view:assigned", "partners.view", "trips.view:assigned", "ai.view"]),
        Role(organizationId, RoleKeys.Secretary, "Secretary", "business",
            "Thư ký: điều phối lịch họp, thư mời, biên bản, văn bản đến/đi và hồ sơ trình ký.",
            ["meetings.view", "meetings.create", "meetings.update",
             "calendar.view:assigned", "calendar.manage:assigned",
             "tasks.view:assigned", "tasks.create:assigned",
             "approvals.view:assigned", "documents.view:assigned", "documents.create", "documents.update:assigned"]),
        Role(organizationId, RoleKeys.Specialist, "Specialist", "business",
            "Chuyên viên: xử lý chuyên môn, quản lý tài liệu được giao, gửi đề xuất.",
            ["documents.view:assigned", "documents.create:assigned", "reports.view:own", "meetings.create:own"]),
        Role(organizationId, RoleKeys.Employee, "Employee", "business",
            "Nhân viên: nhận việc, cập nhật tiến độ, tham gia họp, gửi đề xuất.",
            ["documents.view:assigned", "documents.create:own"]),
        Role(organizationId, RoleKeys.Guest, "Guest", "business",
            "Khách/đối tác: chỉ xem lịch họp và tài liệu được mời.",
            ["meetings.view:assigned", "documents.view:assigned"])
    ];

    private static DeskRole Role(string organizationId, string key, string name, string level, string description, string[] permissions) =>
        new()
        {
            OrganizationId = organizationId,
            Key = key,
            Name = name,
            Description = description,
            Permissions = PermissionCatalog.Normalize(permissions),
            Level = level,
            IsSystem = true
        };
}
