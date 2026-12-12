using VyshBuild;

namespace Analyze
{
    internal static class Program
    {
        private static string data = "";

        private static void Main(string[] args)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
            builder.Services.AddProblemDetails();
            builder.Services.AddHttpClient("store", client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["STORE_URL"] ?? "http://localhost:5001");
                client.Timeout = TimeSpan.FromSeconds(5);
            });
            data = builder.Configuration["DATA_DIR"] ?? Path.Combine(Path.GetTempPath(), "vyshbuild", "reports");
            Directory.CreateDirectory(data);

            WebApplication app = builder.Build();
            app.UseExceptionHandler();
            app.MapGet("/health", () => Results.Ok(new { service = "analyze" }));
            app.MapPost("/reports", AnalyzeFile);
            app.MapGet("/reports/{id:guid}", GetReport);
            app.MapGet("/reports", ListReports);
            app.Run();
        }

        private static async Task<IResult> AnalyzeFile(AnalysisRequest request, IHttpClientFactory clients)
        {
            if (request.SubmissionId == Guid.Empty || request.ArtifactId == Guid.Empty ||
                string.IsNullOrWhiteSpace(request.Student) || string.IsNullOrWhiteSpace(request.Assignment))
            {
                return Results.BadRequest(new { error = "Укажите сдачу, артефакт, студента и задание." });
            }

            try
            {
                HttpClient store = clients.CreateClient("store");
                using HttpResponseMessage response = await store.GetAsync("/artifacts/" + request.ArtifactId);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return Results.NotFound(new { error = "Артефакт не найден в Store." });
                }

                response.EnsureSuccessStatusCode();
                byte[] file = await response.Content.ReadAsByteArrayAsync();
                bool success = file.Length > 0;
                BuildReport report = new BuildReport
                {
                    SubmissionId = request.SubmissionId,
                    ArtifactId = request.ArtifactId,
                    Student = request.Student,
                    Assignment = request.Assignment,
                    FileName = request.FileName,
                    CheckedAt = DateTimeOffset.UtcNow,
                    Status = success ? "passed" : "failed",
                    Success = success,
                    Size = file.LongLength,
                    Details = success ? "Файл не пустой. Минимальная проверка пройдена." : "Файл пустой. Проверка не пройдена."
                };
                JsonStorage.Save(data, report.SubmissionId, report);
                return Results.Created("/reports/" + report.SubmissionId, report);
            }
            catch (HttpRequestException exception)
            {
                return ServiceError.Reply("Store", exception, request.SubmissionId);
            }
            catch (TaskCanceledException exception)
            {
                return ServiceError.Reply("Store", exception, request.SubmissionId);
            }
        }

        private static IResult GetReport(Guid id)
        {
            BuildReport? report = JsonStorage.Get<BuildReport>(data, id);
            if (report == null)
            {
                return Results.NotFound(new { error = "Отчёт не найден." });
            }

            return Results.Ok(report);
        }

        private static IResult ListReports(string? assignment)
        {
            List<BuildReport> result = new List<BuildReport>();
            foreach (BuildReport report in JsonStorage.All<BuildReport>(data))
            {
                if (assignment == null || report.Assignment == assignment)
                {
                    result.Add(report);
                }
            }

            return Results.Ok(result);
        }
    }
}
