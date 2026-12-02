using ExecutiveDesk.Api.Security;

namespace ExecutiveDesk.Api.Endpoints;

/// <summary>Các quy tắc phạm vi dùng chung. Mọi kiểm tra quyền đều chạy ở backend.</summary>
public static class Guards
{
    public static IResult Denied(string message = "Bạn không có quyền thực hiện thao tác này.") =>
        Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);

    public static IResult NotMember() =>
        Results.Json(new { message = "Phiên làm việc không thuộc tổ chức này. Hãy chuyển tổ chức hoặc đăng nhập lại." },
            statusCode: StatusCodes.Status403Forbidden);

    public static IResult Invalid(string message) => Results.BadRequest(new { message });

    /// <summary>
    /// Phạm vi <paramref name="scope"/> có bao một bản ghi thuộc <paramref name="department"/>
    /// và liên quan tới <paramref name="people"/> (người tạo, người được giao, người tham dự...) hay không.
    /// </summary>
    public static bool Covers(DataScope scope, MemberContext ctx, string department, IEnumerable<string> people)
    {
        var involved = people.Where(p => !string.IsNullOrEmpty(p)).ToHashSet();
        return scope switch
        {
            DataScope.Organization => true,
            DataScope.Department => department == ctx.Department || involved.Overlaps(ctx.People),
            DataScope.Assigned => involved.Overlaps(ctx.People),
            DataScope.Own => involved.Contains(ctx.UserId),
            _ => false
        };
    }

    public static bool CoversMember(DataScope scope, MemberContext ctx, DeskMembership target) =>
        Covers(scope, ctx, target.Department, [target.UserId]);

    public static string Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Trim();
        return text.Length > max ? text[..max] : text;
    }
}
