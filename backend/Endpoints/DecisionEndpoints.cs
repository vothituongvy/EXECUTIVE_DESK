using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api
{
    public sealed class DecisionOption
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Note { get; set; } = "";
    }

    public sealed class DecisionCriterion
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Trọng số 1–10: tiêu chí càng quan trọng càng cao.</summary>
        public int Weight { get; set; } = 5;
    }

    public sealed class DecisionScore
    {
        public string OptionKey { get; set; } = "";
        public string CriterionKey { get; set; } = "";
        /// <summary>1 (kém) – 5 (tốt).</summary>
        public int Score { get; set; } = 3;
    }

    /// <summary>Ma trận so sánh phương án: phương án × tiêu chí có trọng số; lưu cả quyết định cuối cùng.</summary>
    public sealed class DeskDecision
    {
        [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public string OrganizationId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Context { get; set; } = "";
        public string Department { get; set; } = "";
        public List<DecisionOption> Options { get; set; } = [];
        public List<DecisionCriterion> Criteria { get; set; } = [];
        public List<DecisionScore> Scores { get; set; } = [];
        /// <summary>draft | decided</summary>
        public string Status { get; set; } = "draft";
        public string? ChosenOptionKey { get; set; }
        public string Outcome { get; set; } = "";
        public string CreatedBy { get; set; } = "";
        public string? DecidedBy { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? DecidedAt { get; set; }
    }
}

namespace ExecutiveDesk.Api.Endpoints
{
    public sealed record DecisionOptionInput(string? Key, string? Name, string? Note);
    public sealed record DecisionCriterionInput(string? Key, string? Name, int? Weight);
    public sealed record DecisionScoreInput(string? OptionKey, string? CriterionKey, int? Score);
    public sealed record DecisionRequest(string? Title, string? Context, DecisionOptionInput[]? Options,
        DecisionCriterionInput[]? Criteria, DecisionScoreInput[]? Scores);
    public sealed record DecideRequest(string? OptionKey, string? Outcome);

    /// <summary>Hỗ trợ ra quyết định: khối lượng & gợi ý người nhận việc, rủi ro trễ hạn, phân tích đề xuất, ma trận phương án.</summary>
    public static class DecisionEndpoints
    {
        public static void MapDecisionEndpoints(this WebApplication app)
        {
            var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

            // ── Gợi ý người nhận việc ──
            org.MapGet("/decisions/assignees", async (string organizationId, string? department, ClaimsPrincipal principal,
                AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.IsGuest) return Denied();
                return Results.Ok(await DecisionAnalytics.AssigneesAsync(db, ctx, department));
            });

            // ── Rủi ro trễ hạn, dự án đáng lo, khối lượng theo người ──
            org.MapGet("/decisions/risks", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.Scope("tasks.view") == DataScope.None) return Denied();
                return Results.Ok(await DecisionAnalytics.RisksAsync(db, ctx));
            });

            // ── Phân tích đề xuất trước khi duyệt ──
            org.MapGet("/approvals/{approvalId}/insights", async (string organizationId, string approvalId,
                ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var scope = ctx.Scope("approvals.view");
                if (scope == DataScope.None) return Denied();
                var approval = await db.Approvals.Find(WorkEndpoints.ApprovalVisibility(ctx, scope)
                    & Builders<DeskApproval>.Filter.Eq(x => x.Id, approvalId)).FirstOrDefaultAsync();
                if (approval is null) return Results.NotFound(new { message = "Không tìm thấy đề xuất." });
                // Số liệu tổng hợp chỉ dành cho người có thẩm quyền duyệt hoặc quản lý xem cấp phòng ban trở lên.
                if (!WorkEndpoints.CanDecide(approval, ctx, "approve").Allowed && scope < DataScope.Department)
                    return Denied("Phân tích chỉ dành cho người duyệt hoặc quản lý.");
                return Results.Ok(await ApprovalInsightsAsync(db, approval));
            });

            // ── Ma trận so sánh phương án ──
            org.MapGet("/decisions", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var scope = ctx.Scope("decisions.view");
                if (scope == DataScope.None && ctx.Scope("decisions.create") == DataScope.None)
                    return Results.Ok(new { canCreate = false, items = Array.Empty<object>() });
                var list = await db.Decisions.Find(Visibility(ctx)).SortByDescending(x => x.UpdatedAt).Limit(200).ToListAsync();
                var names = await db.NamesAsync(list.Select(x => x.CreatedBy));
                return Results.Ok(new
                {
                    canCreate = ctx.Scope("decisions.create") != DataScope.None,
                    items = list.Select(d =>
                    {
                        var ranking = Rank(d);
                        return new
                        {
                            d.Id, d.Title, d.Status, d.Department, d.CreatedAt, d.UpdatedAt, d.DecidedAt,
                            createdByName = names.GetValueOrDefault(d.CreatedBy, ""),
                            optionCount = d.Options.Count,
                            criterionCount = d.Criteria.Count,
                            leading = ranking.FirstOrDefault()?.Name,
                            chosen = d.Options.FirstOrDefault(o => o.Key == d.ChosenOptionKey)?.Name
                        };
                    })
                });
            });

            org.MapGet("/decisions/{decisionId}", async (string organizationId, string decisionId, ClaimsPrincipal principal,
                AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var decision = await db.Decisions.Find(Visibility(ctx) & Builders<DeskDecision>.Filter.Eq(x => x.Id, decisionId)).FirstOrDefaultAsync();
                if (decision is null) return Results.NotFound(new { message = "Không tìm thấy quyết định." });
                return Results.Ok(await DetailAsync(db, ctx, decision));
            });

            org.MapPost("/decisions", async (string organizationId, DecisionRequest request, ClaimsPrincipal principal,
                AccessControl access, DeskDb db, AuditWriter audit) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                if (ctx.Scope("decisions.create") == DataScope.None) return Denied("Bạn chưa có quyền tạo phân tích quyết định.");
                var decision = new DeskDecision { OrganizationId = organizationId, CreatedBy = ctx.UserId, Department = ctx.Department };
                var error = Apply(decision, request);
                if (error is not null) return Invalid(error);
                await db.Decisions.InsertOneAsync(decision);
                await audit.WriteAsync(organizationId, ctx.UserId, "decision.created", decision.Id, decision.Title);
                return Results.Created($"/api/organizations/{organizationId}/decisions/{decision.Id}", await DetailAsync(db, ctx, decision));
            });

            org.MapPut("/decisions/{decisionId}", async (string organizationId, string decisionId, DecisionRequest request,
                ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var decision = await db.Decisions.Find(Visibility(ctx) & Builders<DeskDecision>.Filter.Eq(x => x.Id, decisionId)).FirstOrDefaultAsync();
                if (decision is null) return Results.NotFound(new { message = "Không tìm thấy quyết định." });
                if (!CanEdit(ctx, decision)) return Denied("Chỉ người tạo hoặc người có quyền tạo quyết định trong phạm vi này mới sửa được.");
                if (decision.Status == "decided") return Results.Conflict(new { message = "Quyết định đã chốt, không sửa được nữa." });
                var error = Apply(decision, request);
                if (error is not null) return Invalid(error);
                decision.UpdatedAt = DateTime.UtcNow;
                await db.Decisions.ReplaceOneAsync(x => x.Id == decision.Id, decision);
                return Results.Ok(await DetailAsync(db, ctx, decision));
            });

            org.MapPost("/decisions/{decisionId}/decide", async (string organizationId, string decisionId, DecideRequest request,
                ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var decision = await db.Decisions.Find(Visibility(ctx) & Builders<DeskDecision>.Filter.Eq(x => x.Id, decisionId)).FirstOrDefaultAsync();
                if (decision is null) return Results.NotFound(new { message = "Không tìm thấy quyết định." });
                if (!CanEdit(ctx, decision)) return Denied();
                if (decision.Status == "decided") return Results.Conflict(new { message = "Quyết định đã được chốt." });
                var option = decision.Options.FirstOrDefault(o => o.Key == request.OptionKey);
                if (option is null) return Invalid("Chọn một phương án.");
                decision.Status = "decided";
                decision.ChosenOptionKey = option.Key;
                decision.Outcome = Trim(request.Outcome, 2000);
                decision.DecidedBy = ctx.UserId;
                decision.DecidedAt = DateTime.UtcNow;
                decision.UpdatedAt = DateTime.UtcNow;
                await db.Decisions.ReplaceOneAsync(x => x.Id == decision.Id, decision);
                await audit.WriteAsync(organizationId, ctx.UserId, "decision.decided", decision.Id, $"{decision.Title} → {option.Name}");
                return Results.Ok(await DetailAsync(db, ctx, decision));
            });

            org.MapDelete("/decisions/{decisionId}", async (string organizationId, string decisionId, ClaimsPrincipal principal,
                AccessControl access, DeskDb db, AuditWriter audit) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var decision = await db.Decisions.Find(x => x.Id == decisionId && x.OrganizationId == organizationId).FirstOrDefaultAsync();
                if (decision is null) return Results.NotFound(new { message = "Không tìm thấy quyết định." });
                if (decision.CreatedBy != ctx.UserId) return Denied("Chỉ người tạo mới xóa được.");
                await db.Decisions.DeleteOneAsync(x => x.Id == decision.Id);
                await audit.WriteAsync(organizationId, ctx.UserId, "decision.deleted", decision.Id, decision.Title);
                return Results.NoContent();
            });
        }

        // ───────── Phân tích đề xuất ─────────

        private static async Task<object> ApprovalInsightsAsync(DeskDb db, DeskApproval approval)
        {
            var since = DateTime.UtcNow.AddDays(-365);
            var history = await db.Approvals.Find(x => x.OrganizationId == approval.OrganizationId
                    && x.Id != approval.Id && x.CreatedAt >= since)
                .Project(x => new { x.Department, x.RequesterId, x.Status, x.Amount, x.Title, x.CreatedAt }).ToListAsync();

            var sameDepartment = history.Where(x => x.Department == approval.Department).ToList();
            var decided = sameDepartment.Where(x => x.Status is ApprovalStatuses.Approved or ApprovalStatuses.Rejected).ToList();
            double? approvalRate = decided.Count >= 3 ? (double)decided.Count(x => x.Status == ApprovalStatuses.Approved) / decided.Count : null;
            var approvedAmounts = sameDepartment.Where(x => x.Status == ApprovalStatuses.Approved && x.Amount > 0m)
                .Select(x => x.Amount!.Value).OrderBy(x => x).ToList();
            decimal? median = approvedAmounts.Count >= 3 ? Percentile(approvedAmounts, 0.5m) : null;
            decimal? p75 = approvedAmounts.Count >= 3 ? Percentile(approvedAmounts, 0.75m) : null;
            decimal? max = approvedAmounts.Count > 0 ? approvedAmounts[^1] : null;
            int? percentile = approval.Amount is { } amt && approvedAmounts.Count >= 3
                ? (int)Math.Round(100.0 * approvedAmounts.Count(x => x <= amt) / approvedAmounts.Count)
                : null;

            var byRequester = history.Where(x => x.RequesterId == approval.RequesterId).ToList();
            var requester = new
            {
                total = byRequester.Count,
                approved = byRequester.Count(x => x.Status == ApprovalStatuses.Approved),
                rejected = byRequester.Count(x => x.Status == ApprovalStatuses.Rejected),
                changesRequested = byRequester.Count(x => x.Status == ApprovalStatuses.ChangesRequested),
                pending = byRequester.Count(x => x.Status == ApprovalStatuses.Pending)
            };

            var flags = new List<(string Level, string Text)>();
            void Flag(string level, string text) => flags.Add((level, text));
            if (approval.Amount is { } amount)
            {
                if (median is { } m && m > 0 && amount > m * 2)
                    Flag("warning", $"Số tiền cao gấp {Math.Round(amount / m, 1)} lần mức thường được duyệt của phòng ({Money(m)}).");
                if (max is { } top && approvedAmounts.Count >= 3 && amount > top)
                    Flag("warning", $"Cao hơn mọi đề xuất đã duyệt của phòng trong 12 tháng (cao nhất {Money(top)}).");
                if (median is { } m2 && amount <= m2)
                    Flag("ok", "Số tiền nằm trong mức thường gặp của phòng.");
            }
            else
            {
                Flag("info", "Đề xuất không ghi số tiền.");
            }
            if (approvedAmounts.Count < 3 && approval.Amount is not null)
                Flag("info", "Phòng ban chưa đủ dữ liệu lịch sử (dưới 3 đề xuất có số tiền đã duyệt) để so sánh.");
            var decidedByRequester = requester.approved + requester.rejected;
            if (decidedByRequester >= 3 && requester.rejected * 2 > decidedByRequester)
                Flag("info", $"Người đề xuất có {requester.rejected}/{decidedByRequester} đề xuất bị từ chối trong 12 tháng.");
            var normalizedTitle = approval.Title.Trim().ToLowerInvariant();
            if (byRequester.Any(x => x.CreatedAt >= DateTime.UtcNow.AddDays(-30) && x.Title.Trim().ToLowerInvariant() == normalizedTitle))
                Flag("warning", "Người đề xuất đã gửi đề xuất cùng tiêu đề trong 30 ngày qua — kiểm tra trùng lặp.");
            if (approval.Description.Trim().Length < 30)
                Flag("info", "Phần mô tả ngắn; có thể cần yêu cầu bổ sung lý do và chi tiết.");
            if (approval.DueAt is { } due && approval.Status == ApprovalStatuses.Pending)
            {
                var hours = (due - DateTime.UtcNow).TotalHours;
                if (hours < 0) Flag("warning", "Đã quá hạn xử lý đề xuất.");
                else if (hours <= 48) Flag("warning", $"Cần xử lý trong {Math.Max(1, (int)Math.Round(hours))} giờ tới.");
            }
            var waitingDays = (int)(DateTime.UtcNow - approval.CreatedAt).TotalDays;
            if (approval.Status == ApprovalStatuses.Pending && waitingDays >= 7)
                Flag("info", $"Đề xuất đã chờ {waitingDays} ngày.");

            var warnings = flags.Count(f => f.Level == "warning");
            return new
            {
                department = new
                {
                    name = approval.Department,
                    decidedCount = decided.Count,
                    approvalRate,
                    approvedWithAmount = approvedAmounts.Count,
                    medianAmount = median,
                    p75Amount = p75,
                    maxApprovedAmount = max,
                    amountPercentile = percentile
                },
                requester,
                flags = flags.Select(f => new { level = f.Level, text = f.Text }),
                summary = warnings == 0
                    ? "Không thấy dấu hiệu bất thường so với dữ liệu 12 tháng qua. Quyết định cuối cùng vẫn thuộc về người duyệt."
                    : $"Có {warnings} điểm cần xem kỹ trước khi duyệt (xem danh sách bên dưới)."
            };
        }

        private static decimal Percentile(List<decimal> sorted, decimal p)
        {
            var position = (sorted.Count - 1) * p;
            var lower = (int)Math.Floor(position);
            var upper = (int)Math.Ceiling(position);
            return lower == upper ? sorted[lower] : sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
        }

        private static string Money(decimal value) => $"{value:#,0} đ";

        // ───────── Ma trận phương án ─────────

        private static FilterDefinition<DeskDecision> Visibility(MemberContext ctx)
        {
            var f = Builders<DeskDecision>.Filter;
            var inOrg = f.Eq(x => x.OrganizationId, ctx.OrganizationId);
            var mine = f.In(x => x.CreatedBy, ctx.People);
            var scope = (DataScope)Math.Max((int)ctx.Scope("decisions.view"), (int)ctx.Scope("decisions.create"));
            return scope switch
            {
                DataScope.Organization => inOrg,
                DataScope.Department => inOrg & (f.Eq(x => x.Department, ctx.Department) | mine),
                DataScope.None => inOrg & f.Eq(x => x.Id, "__none__"),
                _ => inOrg & mine
            };
        }

        private static bool CanEdit(MemberContext ctx, DeskDecision decision) =>
            decision.CreatedBy == ctx.UserId || Covers(ctx.Scope("decisions.create"), ctx, decision.Department, [decision.CreatedBy]);

        /// <summary>Kiểm tra và ghi dữ liệu ma trận; trả về thông báo lỗi hoặc null.</summary>
        private static string? Apply(DeskDecision decision, DecisionRequest request)
        {
            var title = Trim(request.Title, 200);
            if (title.Length < 3) return "Nhập vấn đề cần quyết định (ít nhất 3 ký tự).";
            var options = (request.Options ?? []).Where(o => !string.IsNullOrWhiteSpace(o.Name)).ToList();
            var criteria = (request.Criteria ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            if (options.Count is < 2 or > 8) return "Cần từ 2 đến 8 phương án.";
            if (criteria.Count is < 1 or > 10) return "Cần từ 1 đến 10 tiêu chí.";

            var newOptions = options.Select((o, i) => new DecisionOption
            {
                Key = Key(o.Key, $"o{i + 1}"), Name = Trim(o.Name, 120), Note = Trim(o.Note, 500)
            }).ToList();
            var newCriteria = criteria.Select((c, i) => new DecisionCriterion
            {
                Key = Key(c.Key, $"c{i + 1}"), Name = Trim(c.Name, 120), Weight = Math.Clamp(c.Weight ?? 5, 1, 10)
            }).ToList();
            if (newOptions.Select(o => o.Key).Distinct().Count() != newOptions.Count
                || newCriteria.Select(c => c.Key).Distinct().Count() != newCriteria.Count)
                return "Mã phương án hoặc tiêu chí bị trùng.";

            var optionKeys = newOptions.Select(o => o.Key).ToHashSet();
            var criterionKeys = newCriteria.Select(c => c.Key).ToHashSet();
            var scores = (request.Scores ?? [])
                .Where(s => s.OptionKey is not null && s.CriterionKey is not null
                    && optionKeys.Contains(s.OptionKey) && criterionKeys.Contains(s.CriterionKey))
                .GroupBy(s => (s.OptionKey!, s.CriterionKey!))
                .Select(g => new DecisionScore { OptionKey = g.Key.Item1, CriterionKey = g.Key.Item2, Score = Math.Clamp(g.Last().Score ?? 3, 1, 5) })
                .ToList();

            decision.Title = title;
            decision.Context = Trim(request.Context, 3000);
            decision.Options = newOptions;
            decision.Criteria = newCriteria;
            decision.Scores = scores;
            return null;
        }

        private static string Key(string? value, string fallback)
        {
            var key = Trim(value, 40);
            return key.Length == 0 ? fallback : key;
        }

        public sealed record RankedOption(string Key, string Name, double Score, int Rank);

        /// <summary>Điểm mỗi phương án = Σ(trọng số × điểm) / Σ(trọng số × 5) × 100. Ô chưa chấm tính 3 (trung bình).</summary>
        public static List<RankedOption> Rank(DeskDecision decision, string? excludeCriterion = null)
        {
            var criteria = decision.Criteria.Where(c => c.Key != excludeCriterion).ToList();
            var maxTotal = criteria.Sum(c => c.Weight * 5.0);
            var ranked = decision.Options.Select(o =>
            {
                var total = criteria.Sum(c => c.Weight * (double)(decision.Scores
                    .FirstOrDefault(s => s.OptionKey == o.Key && s.CriterionKey == c.Key)?.Score ?? 3));
                return (o.Key, o.Name, Score: maxTotal > 0 ? Math.Round(total / maxTotal * 100, 1) : 0);
            }).OrderByDescending(x => x.Score).ToList();
            return ranked.Select((x, i) => new RankedOption(x.Key, x.Name, x.Score, i + 1)).ToList();
        }

        private static async Task<object> DetailAsync(DeskDb db, MemberContext ctx, DeskDecision decision)
        {
            var ranking = Rank(decision);
            var leader = ranking.FirstOrDefault();
            var runnerUp = ranking.Skip(1).FirstOrDefault();
            // Độ vững: bỏ lần lượt từng tiêu chí, phương án dẫn đầu có đổi không?
            var sensitive = decision.Criteria.Count > 1 && leader is not null
                ? decision.Criteria.Where(c => Rank(decision, c.Key).FirstOrDefault()?.Key != leader.Key).Select(c => c.Name).ToArray()
                : Array.Empty<string>();
            var margin = leader is not null && runnerUp is not null ? Math.Round(leader.Score - runnerUp.Score, 1) : 0;
            var advice = leader is null ? "" :
                runnerUp is null ? $"Chỉ có một phương án: {leader.Name}." :
                margin < 5 ? $"“{leader.Name}” và “{runnerUp.Name}” gần như ngang nhau (chênh {margin} điểm). Nên cân nhắc thêm tiêu chí hoặc xem lại trọng số." :
                sensitive.Length > 0 ? $"“{leader.Name}” dẫn đầu nhưng phụ thuộc vào tiêu chí: {string.Join(", ", sensitive)}. Hãy chắc chắn trọng số các tiêu chí này phản ánh đúng ưu tiên." :
                $"“{leader.Name}” dẫn đầu rõ ràng (hơn {margin} điểm) và giữ vị trí khi bỏ bất kỳ tiêu chí nào.";
            var names = await db.NamesAsync([decision.CreatedBy, decision.DecidedBy]);
            return new
            {
                decision.Id, decision.Title, decision.Context, decision.Department, decision.Status,
                decision.Options, decision.Criteria, decision.Scores,
                decision.ChosenOptionKey, decision.Outcome, decision.CreatedAt, decision.UpdatedAt, decision.DecidedAt,
                createdByName = names.GetValueOrDefault(decision.CreatedBy, ""),
                decidedByName = decision.DecidedBy is null ? null : names.GetValueOrDefault(decision.DecidedBy),
                canEdit = CanEdit(ctx, decision),
                canDelete = decision.CreatedBy == ctx.UserId,
                ranking,
                sensitiveCriteria = sensitive,
                margin,
                advice
            };
        }
    }
}
