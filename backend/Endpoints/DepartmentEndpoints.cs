using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api
{
    /// <summary>Phòng ban do quản trị tổ chức tạo. Thành viên/công việc... tham chiếu phòng ban theo tên.</summary>
    public sealed class DeskDepartment
    {
        [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public string OrganizationId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string? ManagerId { get; set; }
        public string CreatedBy { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}

namespace ExecutiveDesk.Api.Endpoints
{
    public sealed record DepartmentRequest(string? Name, string? Description, string? ManagerId);

    /// <summary>Quản lý phòng ban: Owner/Organization Admin (quyền departments.*) tạo, đổi tên, xóa.</summary>
    public static class DepartmentEndpoints
    {
        private const int MaxName = 80;
        private const int MaxDescription = 300;

        public static void MapDepartmentEndpoints(this WebApplication app)
        {
            var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

            org.MapGet("/departments", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.IsGuest) return Denied();

                var departments = await db.Departments.Find(x => x.OrganizationId == organizationId)
                    .SortBy(x => x.Name).ToListAsync();
                var members = await db.Memberships.Find(x =>
                        x.OrganizationId == organizationId && x.Status == MemberStatuses.Active)
                    .Project(x => new { x.UserId, x.Department }).ToListAsync();
                var counts = members.Where(x => !string.IsNullOrWhiteSpace(x.Department))
                    .GroupBy(x => x.Department).ToDictionary(x => x.Key, x => x.Count());
                var names = await db.NamesAsync(departments.Where(x => x.ManagerId is not null).Select(x => x.ManagerId!));

                var saved = departments.Select(d => new
                {
                    id = (string?)d.Id,
                    name = d.Name,
                    description = d.Description,
                    managerId = d.ManagerId,
                    managerName = d.ManagerId is null ? null : names.GetValueOrDefault(d.ManagerId),
                    memberCount = counts.GetValueOrDefault(d.Name),
                    createdAt = (DateTime?)d.CreatedAt
                });
                // Tên phòng ban đang được dùng trên thành viên nhưng chưa được tạo chính thức (dữ liệu cũ).
                var savedNames = departments.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unsaved = counts.Keys.Where(name => !savedNames.Contains(name)).OrderBy(x => x).Select(name => new
                {
                    id = (string?)null,
                    name,
                    description = "",
                    managerId = (string?)null,
                    managerName = (string?)null,
                    memberCount = counts[name],
                    createdAt = (DateTime?)null
                });

                return Results.Ok(new
                {
                    canCreate = ctx.Scope("departments.create") == DataScope.Organization,
                    canUpdate = ctx.Scope("departments.update") == DataScope.Organization,
                    canDelete = ctx.Scope("departments.delete") == DataScope.Organization,
                    departments = saved.Concat(unsaved).OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase)
                });
            });

            org.MapPost("/departments", async (string organizationId, DepartmentRequest request, ClaimsPrincipal principal,
                AccessControl access, DeskDb db, AuditWriter audit) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.Scope("departments.create") != DataScope.Organization)
                    return Denied("Chỉ chủ sở hữu hoặc quản trị viên tổ chức mới tạo được phòng ban.");

                var name = Trim(request.Name, MaxName);
                if (name.Length < 2) return Invalid("Tên phòng ban cần ít nhất 2 ký tự.");
                if (await NameTakenAsync(db, organizationId, name, null))
                    return Results.Conflict(new { message = "Đã có phòng ban trùng tên." });
                var managerId = await ValidManagerAsync(db, organizationId, request.ManagerId);
                if (managerId == "") return Invalid("Trưởng phòng phải là thành viên đang hoạt động của tổ chức.");

                var department = new DeskDepartment
                {
                    OrganizationId = organizationId,
                    Name = name,
                    Description = Trim(request.Description, MaxDescription),
                    ManagerId = managerId,
                    CreatedBy = ctx.UserId
                };
                await db.Departments.InsertOneAsync(department);
                await audit.WriteAsync(organizationId, ctx.UserId, "department.created", department.Id, department.Name);
                return Results.Created($"/api/organizations/{organizationId}/departments/{department.Id}",
                    new { department.Id, department.Name });
            });

            org.MapPatch("/departments/{departmentId}", async (string organizationId, string departmentId, DepartmentRequest request,
                ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.Scope("departments.update") != DataScope.Organization)
                    return Denied("Chỉ chủ sở hữu hoặc quản trị viên tổ chức mới sửa được phòng ban.");

                var department = await db.Departments.Find(x => x.Id == departmentId && x.OrganizationId == organizationId)
                    .FirstOrDefaultAsync();
                if (department is null) return Results.NotFound(new { message = "Không tìm thấy phòng ban." });

                var name = request.Name is null ? department.Name : Trim(request.Name, MaxName);
                if (name.Length < 2) return Invalid("Tên phòng ban cần ít nhất 2 ký tự.");
                if (!string.Equals(name, department.Name, StringComparison.Ordinal)
                    && await NameTakenAsync(db, organizationId, name, department.Id))
                    return Results.Conflict(new { message = "Đã có phòng ban trùng tên." });
                var managerId = request.ManagerId is null ? department.ManagerId : await ValidManagerAsync(db, organizationId, request.ManagerId);
                if (managerId == "") return Invalid("Trưởng phòng phải là thành viên đang hoạt động của tổ chức.");

                var oldName = department.Name;
                department.Name = name;
                if (request.Description is not null) department.Description = Trim(request.Description, MaxDescription);
                department.ManagerId = managerId;
                department.UpdatedAt = DateTime.UtcNow;
                await db.Departments.ReplaceOneAsync(x => x.Id == department.Id, department);

                if (!string.Equals(oldName, name, StringComparison.Ordinal))
                {
                    await RenameEverywhereAsync(db, organizationId, oldName, name);
                    await access.InvalidateAsync(organizationId);
                    await audit.WriteAsync(organizationId, ctx.UserId, "department.renamed", department.Id, $"{oldName} → {name}");
                }
                else
                {
                    await audit.WriteAsync(organizationId, ctx.UserId, "department.updated", department.Id, department.Name);
                }
                return Results.Ok(new { department.Id, department.Name });
            });

            org.MapDelete("/departments/{departmentId}", async (string organizationId, string departmentId,
                ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.Scope("departments.delete") != DataScope.Organization)
                    return Denied("Chỉ chủ sở hữu hoặc quản trị viên tổ chức mới xóa được phòng ban.");

                var department = await db.Departments.Find(x => x.Id == departmentId && x.OrganizationId == organizationId)
                    .FirstOrDefaultAsync();
                if (department is null) return Results.NotFound(new { message = "Không tìm thấy phòng ban." });
                var memberCount = await db.Memberships.CountDocumentsAsync(x =>
                    x.OrganizationId == organizationId && x.Department == department.Name && x.Status == MemberStatuses.Active);
                if (memberCount > 0)
                    return Results.Conflict(new { message = $"Phòng ban còn {memberCount} thành viên. Hãy chuyển họ sang phòng ban khác trước khi xóa." });

                await db.Departments.DeleteOneAsync(x => x.Id == department.Id);
                await audit.WriteAsync(organizationId, ctx.UserId, "department.deleted", department.Id, department.Name);
                return Results.NoContent();
            });
        }

        private static async Task<bool> NameTakenAsync(DeskDb db, string organizationId, string name, string? exceptId)
        {
            var existing = await db.Departments.Find(x => x.OrganizationId == organizationId)
                .Project(x => new { x.Id, x.Name }).ToListAsync();
            return existing.Any(x => x.Id != exceptId && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>null = không chọn trưởng phòng; "" = không hợp lệ; còn lại = userId hợp lệ.</summary>
        private static async Task<string?> ValidManagerAsync(DeskDb db, string organizationId, string? managerId)
        {
            if (string.IsNullOrWhiteSpace(managerId)) return null;
            var exists = await db.Memberships.Find(x => x.OrganizationId == organizationId && x.UserId == managerId
                && x.Status == MemberStatuses.Active).AnyAsync();
            return exists ? managerId : "";
        }

        /// <summary>Đổi tên phòng ban trên mọi dữ liệu đang tham chiếu tên cũ.</summary>
        private static async Task RenameEverywhereAsync(DeskDb db, string organizationId, string oldName, string newName)
        {
            await db.Memberships.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskMembership>.Update.Set(x => x.Department, newName));
            await db.Invitations.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskInvitation>.Update.Set(x => x.Department, newName));
            await db.Projects.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskProject>.Update.Set(x => x.Department, newName));
            await db.Tasks.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskTask>.Update.Set(x => x.Department, newName));
            await db.Meetings.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskMeeting>.Update.Set(x => x.Department, newName));
            await db.Approvals.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskApproval>.Update.Set(x => x.Department, newName));
            await db.Documents.UpdateManyAsync(x => x.OrganizationId == organizationId && x.Department == oldName,
                Builders<DeskDocument>.Update.Set(x => x.Department, newName));
        }
    }
}
