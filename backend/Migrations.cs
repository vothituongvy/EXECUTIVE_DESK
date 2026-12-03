using ExecutiveDesk.Api.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace ExecutiveDesk.Api;

public sealed class AppliedMigration
{
    [BsonId] public string Id { get; set; } = "";
    public DateTime AppliedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Cập nhật dữ liệu của tổ chức đã tạo trước đây. Mỗi bước chỉ chạy MỘT lần (ghi vào collection "migrations"),
/// nên quyền mà quản trị viên tự gỡ sau đó sẽ không bị thêm lại.
/// </summary>
public static class DataMigrations
{
    public static async Task ApplyAsync(DeskDb db, ILogger logger)
    {
        await ApplyDecisionPermissionsAsync(db, logger);
        await RunOnceAsync(db, logger, "2026-12-owner-business-permissions", async () =>
        {
            // Giữ mã migration cũ; OwnerPermissions hiện chỉ gồm quyền quản trị.
            await db.Roles.UpdateManyAsync(x => x.Key == RoleKeys.Owner,
                Builders<DeskRole>.Update.Set(x => x.Permissions, PermissionCatalog.Normalize(DefaultRoles.OwnerPermissions)));
        });
        await RunOnceAsync(db, logger, "2026-12-owner-admin-only-permissions", async () =>
        {
            // Sửa cả các tổ chức đã chạy migration cũ cấp thêm quyền nghiệp vụ cho Owner.
            await db.Roles.UpdateManyAsync(x => x.Key == RoleKeys.Owner,
                Builders<DeskRole>.Update.Set(x => x.Permissions, PermissionCatalog.Normalize(DefaultRoles.OwnerPermissions)));
        });

        await RunOnceAsync(db, logger, "2026-12-document-upload-permissions", async () =>
        {
            var additions = new Dictionary<string, string[]>
            {
                [RoleKeys.Ceo] = ["documents.create", "documents.update"],
                [RoleKeys.Deputy] = ["documents.create:department"],
                [RoleKeys.DeptManager] = ["documents.create:department", "documents.update:department"],
                [RoleKeys.Employee] = ["documents.create:own"]
            };
            var keys = additions.Keys.ToArray();
            var roles = await db.Roles.Find(x => x.IsSystem && x.Key != null && keys.Contains(x.Key)).ToListAsync();
            foreach (var role in roles)
            {
                var existingKeys = role.Permissions.Select(p => p.TrimStart('!').Split(':')[0]).ToHashSet();
                var add = additions[role.Key!].Where(p => !existingKeys.Contains(p.Split(':')[0])).ToArray();
                if (add.Length == 0) continue;
                await db.Roles.UpdateOneAsync(x => x.Id == role.Id,
                    Builders<DeskRole>.Update.Set(x => x.Permissions, PermissionCatalog.Normalize(role.Permissions.Concat(add))));
            }
        });
    }

    public static async Task ApplyDecisionPermissionsAsync(DeskDb db, ILogger logger) =>
        await RunOnceAsync(db, logger, "2026-12-decision-support-permissions", async () =>
        {
            var additions = new Dictionary<string, string[]>
            {
                [RoleKeys.Deputy] = ["decisions.create:department"],
                [RoleKeys.DeptManager] = ["decisions.view:department", "decisions.create:department"]
            };
            var keys = additions.Keys.ToArray();
            var roles = await db.Roles.Find(x => x.IsSystem && x.Key != null && keys.Contains(x.Key)).ToListAsync();
            foreach (var role in roles)
            {
                var existing = role.Permissions.Select(p => p.TrimStart('!').Split(':')[0]).ToHashSet();
                var add = additions[role.Key!].Where(p => !existing.Contains(p.Split(':')[0])).ToArray();
                if (add.Length == 0) continue;
                await db.Roles.UpdateOneAsync(x => x.Id == role.Id,
                    Builders<DeskRole>.Update.Set(x => x.Permissions, PermissionCatalog.Normalize(role.Permissions.Concat(add))));
            }
        });

    private static async Task RunOnceAsync(DeskDb db, ILogger logger, string id, Func<Task> apply)
    {
        if (await db.Migrations.Find(x => x.Id == id).AnyAsync()) return;
        await apply();
        try
        {
            await db.Migrations.InsertOneAsync(new AppliedMigration { Id = id });
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Một instance khác đã ghi nhận trước.
        }
        logger.LogInformation("Đã áp dụng cập nhật dữ liệu {Migration}.", id);
    }
}
