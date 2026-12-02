using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExecutiveDesk.Api.Security;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

public sealed record AssistantChatRequest(string? Language, AssistantChatMessage?[]? Messages);
public sealed record AssistantChatMessage(string? Role, string? Content);

public static class AssistantEndpoints
{
    private const int MaxMessages = 8;
    private const int MaxMessageLength = 4000;
    private const int MaxConversationLength = 12000;
    private const string DefaultModel = "gemini-3.5-flash-lite";

    public static void MapAssistantEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        org.MapPost("/assistant/chat", async (string organizationId, AssistantChatRequest? request,
            ClaimsPrincipal principal, AccessControl access, IConfiguration configuration,
            IHttpClientFactory clients, ILoggerFactory loggerFactory, HttpContext httpContext) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (ctx.Scope("ai.view") == DataScope.None) return Denied();

            if (request is null) return Invalid("Cần có câu hỏi trước khi gửi.");
            var apiKey = configuration["Gemini:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey))
                return Results.Json(new
                {
                    message = request.Language == "en"
                        ? "AI is not configured yet. Set the Gemini__ApiKey environment variable on the API server."
                        : "Trợ lý AI chưa được cấu hình. Hãy đặt biến môi trường Gemini__ApiKey trên máy chạy API."
                }, statusCode: StatusCodes.Status503ServiceUnavailable);

            if (request.Messages is null || request.Messages.Length == 0)
                return Invalid("Cần có câu hỏi trước khi gửi.");
            if (request.Messages.Length > MaxMessages)
                return Invalid("Lịch sử hội thoại quá dài. Hãy bắt đầu cuộc trò chuyện mới.");
            if (request.Messages.Any(message =>
                    message is null
                    || message.Role is not ("user" or "assistant")
                    || string.IsNullOrWhiteSpace(message.Content)
                    || message.Content.Length > MaxMessageLength))
                return Invalid("Lịch sử hội thoại không hợp lệ.");

            var messages = request.Messages.Select(message =>
            {
                var validMessage = message!;
                var role = validMessage.Role == "assistant" ? "model" : "user";
                var content = validMessage.Content!.Trim();
                return new { role, content };
            }).ToArray();

            if (messages[^1].role != "user")
                return Invalid("Tin nhắn cuối cùng phải là câu hỏi của bạn.");
            if (messages.Sum(message => message.content.Length) > MaxConversationLength)
                return Invalid("Hội thoại quá dài. Hãy bắt đầu cuộc trò chuyện mới.");

            var model = configuration["Gemini:Model"];
            if (string.IsNullOrWhiteSpace(model)) model = DefaultModel;

            using var upstreamRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
            upstreamRequest.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
            upstreamRequest.Content = JsonContent.Create(new
            {
                systemInstruction = new
                {
                    parts = new[] { new { text = SystemPrompt(request.Language == "en") } }
                },
                contents = messages.Select(message => new
                {
                    role = message.role,
                    parts = new[] { new { text = message.content } }
                }),
                generationConfig = new { temperature = 0.4, maxOutputTokens = 900 }
            });

            var logger = loggerFactory.CreateLogger("ExecutiveDesk.Assistant");
            try
            {
                using var response = await clients.CreateClient("Gemini")
                    .SendAsync(upstreamRequest, httpContext.RequestAborted);

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    return Results.Json(new
                    {
                        message = request.Language == "en"
                            ? "The free AI quota is temporarily exhausted. Please try again later."
                            : "Hạn mức AI miễn phí đang tạm hết. Vui lòng thử lại sau."
                    }, statusCode: StatusCodes.Status429TooManyRequests);

                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Gemini returned HTTP {StatusCode}.", (int)response.StatusCode);
                    return Results.Json(new
                    {
                        message = request.Language == "en"
                            ? "The AI service could not answer. Check the API key, model, and free-tier quota."
                            : "Dịch vụ AI chưa thể trả lời. Hãy kiểm tra API key, model và hạn mức miễn phí."
                    }, statusCode: StatusCodes.Status502BadGateway);
                }

                var result = await response.Content.ReadFromJsonAsync<GeminiResponse>(
                    cancellationToken: httpContext.RequestAborted);
                var answer = string.Join("\n", result?.Candidates?.FirstOrDefault()?.Content?.Parts?
                    .Where(part => !string.IsNullOrWhiteSpace(part.Text))
                    .Select(part => part.Text) ?? []).Trim();

                if (answer.Length == 0)
                {
                    logger.LogWarning("Gemini returned no text candidate.");
                    return Results.Json(new
                    {
                        message = request.Language == "en"
                            ? "The AI service returned no answer. Please try again."
                            : "Dịch vụ AI không trả về nội dung. Vui lòng thử lại."
                    }, statusCode: StatusCodes.Status502BadGateway);
                }

                return Results.Ok(new { answer });
            }
            catch (HttpRequestException exception)
            {
                logger.LogWarning(exception, "Could not reach Gemini.");
                return Results.Json(new
                {
                    message = request.Language == "en"
                        ? "Could not connect to the AI service. Check the API server's internet connection."
                        : "Không kết nối được dịch vụ AI. Hãy kiểm tra kết nối Internet của máy chạy API."
                }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (TaskCanceledException exception) when (!httpContext.RequestAborted.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Gemini request timed out.");
                return Results.Json(new
                {
                    message = request.Language == "en"
                        ? "The AI service took too long to respond. Please try again."
                        : "Dịch vụ AI phản hồi quá lâu. Vui lòng thử lại."
                }, statusCode: StatusCodes.Status504GatewayTimeout);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "Gemini returned an unreadable response.");
                return Results.Json(new
                {
                    message = request.Language == "en"
                        ? "The AI service returned an invalid response. Please try again."
                        : "Dịch vụ AI trả về phản hồi không hợp lệ. Vui lòng thử lại."
                }, statusCode: StatusCodes.Status502BadGateway);
            }
        }).RequireRateLimiting("assistant")
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(64 * 1024));
    }

    private static string SystemPrompt(bool english) => english
        ? """
          You are the Executive Desk assistant. Answer in English.
          Explain the product accurately: Overview summarizes work and meetings; Tasks supports assignments, status, deadlines, and checklists; Projects provides Kanban boards; Documents stores searchable PDF, DOCX, XLSX, PPTX, TXT, PNG, and JPG files up to 8 MB linked to tasks or meetings; Reports filter task progress, overdue work, and workload by date and department and export CSV or print to PDF; Meetings handles schedules and minutes; Approvals handles requests; Delegations grants temporary permissions; Settings includes language, notifications, and password options. Access is permission-based.
          You receive no organization records, live metrics, user profile, or documents. Never claim to know the user's actual company status. You may answer general questions and support decisions using information the user explicitly includes in their messages. For decisions, structure the answer with options, pros and cons, risks, a recommendation, and assumptions; ask concise clarifying questions when essential information is missing. Be clear about uncertainty and do not invent product functions.
          """
        : """
          Bạn là trợ lý của Executive Desk. Trả lời bằng tiếng Việt.
          Giải thích đúng các chức năng hệ thống: Tổng quan tóm tắt công việc và lịch họp; Công việc hỗ trợ giao việc, trạng thái, hạn chót và checklist; Dự án có bảng Kanban; Tài liệu lưu trữ, tìm kiếm tệp PDF, DOCX, XLSX, PPTX, TXT, PNG, JPG tối đa 8 MB và gắn với công việc/cuộc họp; Báo cáo lọc tiến độ, việc trễ hạn và khối lượng theo ngày/phòng ban, xuất CSV hoặc in PDF; Lịch họp quản lý lịch và biên bản; Phê duyệt xử lý đề xuất; Ủy quyền cấp quyền tạm thời; Cài đặt gồm ngôn ngữ, thông báo và mật khẩu. Quyền xem dữ liệu phụ thuộc vai trò và phạm vi.
          Bạn không nhận được hồ sơ tổ chức, số liệu trực tiếp, thông tin người dùng hay tài liệu. Không được nói như thể biết tình hình thực tế của công ty. Có thể trả lời câu hỏi chung và hỗ trợ quyết định dựa trên nội dung người dùng chủ động nhập. Khi tư vấn quyết định, nêu lựa chọn, ưu/nhược điểm, rủi ro, đề xuất và giả định; hỏi ngắn gọn khi thiếu thông tin quan trọng. Nêu rõ điểm chưa chắc chắn và không tự bịa chức năng.
          """;

    private sealed class GeminiResponse
    {
        [JsonPropertyName("candidates")]
        public List<GeminiCandidate>? Candidates { get; init; }
    }

    private sealed class GeminiCandidate
    {
        [JsonPropertyName("content")]
        public GeminiContent? Content { get; init; }
    }

    private sealed class GeminiContent
    {
        [JsonPropertyName("parts")]
        public List<GeminiPart>? Parts { get; init; }
    }

    private sealed class GeminiPart
    {
        [JsonPropertyName("text")]
        public string? Text { get; init; }
    }
}
