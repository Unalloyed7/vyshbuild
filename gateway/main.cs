using VyshBuild;

namespace Gateway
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
            builder.Services.AddHttpClient("analyze", client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["ANALYZE_URL"] ?? "http://localhost:5002");
                client.Timeout = TimeSpan.FromSeconds(5);
            });
            data = builder.Configuration["DATA_DIR"] ?? Path.Combine(Path.GetTempPath(), "vyshbuild", "submissions");
            Directory.CreateDirectory(data);

            WebApplication app = builder.Build();
            app.UseExceptionHandler();
            app.MapGet("/health", () => Results.Ok(new { service = "gateway" }));
            app.MapPost("/submissions", Submit);
            app.MapGet("/submissions/{id:guid}", GetSubmission);
            app.MapGet("/submissions/{id:guid}/file", Download);
            app.MapGet("/submissions/{id:guid}/report", GetReport);
            app.MapGet("/assignments/{assignment}/reports", GetAssignmentReports);
            app.Run();
        }

        private static async Task<IResult> Submit(HttpRequest request, IHttpClientFactory clients)
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "Нужна форма multipart/form-data: student, assignment, file." });
            }

            IFormCollection form = await request.ReadFormAsync(request.HttpContext.RequestAborted);
            string student = form["student"].ToString().Trim();
            string assignment = form["assignment"].ToString().Trim();
            IFormFile? file = form.Files.GetFile("file");
            if (student == "" || assignment == "" || file == null)
            {
                return Results.BadRequest(new { error = "Укажите student, assignment и file." });
            }

            string service = "Store";
            Submission? submission = null;
            try
            {
                HttpClient store = clients.CreateClient("store");
                using Stream stream = file.OpenReadStream();
                using StreamContent content = new StreamContent(stream);
                using HttpResponseMessage saved = await store.PostAsync("/artifacts", content, request.HttpContext.RequestAborted);
                saved.EnsureSuccessStatusCode();
                Artifact artifact = (await saved.Content.ReadFromJsonAsync<Artifact>())!;

                submission = new Submission
                {
                    Id = Guid.NewGuid(),
                    Student = student,
                    Assignment = assignment,
                    FileName = Path.GetFileName(file.FileName),
                    ArtifactId = artifact.Id,
                    SubmittedAt = DateTimeOffset.UtcNow
                };
                JsonStorage.Save(data, submission.Id, submission);

                service = "Analyze";
                HttpClient analyze = clients.CreateClient("analyze");
                AnalysisRequest analysis = new AnalysisRequest
                {
                    SubmissionId = submission.Id,
                    ArtifactId = submission.ArtifactId,
                    Student = submission.Student,
                    Assignment = submission.Assignment,
                    FileName = submission.FileName
                };
                using HttpResponseMessage checkedFile = await analyze.PostAsJsonAsync("/reports", analysis, request.HttpContext.RequestAborted);
                checkedFile.EnsureSuccessStatusCode();
                BuildReport report = (await checkedFile.Content.ReadFromJsonAsync<BuildReport>())!;
                submission.Status = report.Status;
                JsonStorage.Save(data, submission.Id, submission);

                return Results.Created("/submissions/" + submission.Id,
                    new SubmissionResult { Submission = submission, Report = report });
            }
            catch (HttpRequestException exception)
            {
                return FailedSubmission(service, submission, exception);
            }
            catch (TaskCanceledException exception)
            {
                return FailedSubmission(service, submission, exception);
            }
        }

        private static IResult FailedSubmission(string service, Submission? submission, Exception exception)
        {
            if (submission != null)
            {
                submission.Status = exception is TaskCanceledException ? "analysis_timeout" : "analysis_unavailable";
                JsonStorage.Save(data, submission.Id, submission);
            }

            return ServiceError.Reply(service, exception, submission?.Id);
        }

        private static IResult GetSubmission(Guid id)
        {
            Submission? submission = JsonStorage.Get<Submission>(data, id);
            if (submission == null)
            {
                return Results.NotFound(new { error = "Сдача не найдена." });
            }

            return Results.Ok(submission);
        }

        private static async Task<IResult> Download(Guid id, IHttpClientFactory clients)
        {
            Submission? submission = JsonStorage.Get<Submission>(data, id);
            if (submission == null)
            {
                return Results.NotFound(new { error = "Сдача не найдена." });
            }

            try
            {
                HttpClient store = clients.CreateClient("store");
                using HttpResponseMessage response = await store.GetAsync("/artifacts/" + submission.ArtifactId);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return Results.NotFound(new { error = "Артефакт не найден." });
                }

                response.EnsureSuccessStatusCode();
                byte[] file = await response.Content.ReadAsByteArrayAsync();
                return Results.File(file, "application/octet-stream", submission.FileName);
            }
            catch (HttpRequestException exception)
            {
                return ServiceError.Reply("Store", exception, id);
            }
            catch (TaskCanceledException exception)
            {
                return ServiceError.Reply("Store", exception, id);
            }
        }

        private static async Task<IResult> GetReport(Guid id, IHttpClientFactory clients)
        {
            if (JsonStorage.Get<Submission>(data, id) == null)
            {
                return Results.NotFound(new { error = "Сдача не найдена." });
            }

            try
            {
                HttpClient analyze = clients.CreateClient("analyze");
                using HttpResponseMessage response = await analyze.GetAsync("/reports/" + id);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return Results.NotFound(new { error = "Отчёт ещё не сформирован." });
                }

                response.EnsureSuccessStatusCode();
                BuildReport? report = await response.Content.ReadFromJsonAsync<BuildReport>();
                return Results.Ok(report);
            }
            catch (HttpRequestException exception)
            {
                return ServiceError.Reply("Analyze", exception, id);
            }
            catch (TaskCanceledException exception)
            {
                return ServiceError.Reply("Analyze", exception, id);
            }
        }

        private static async Task<IResult> GetAssignmentReports(string assignment, IHttpClientFactory clients)
        {
            try
            {
                HttpClient analyze = clients.CreateClient("analyze");
                string path = "/reports?assignment=" + Uri.EscapeDataString(assignment);
                using HttpResponseMessage response = await analyze.GetAsync(path);
                response.EnsureSuccessStatusCode();
                List<BuildReport> reports = (await response.Content.ReadFromJsonAsync<List<BuildReport>>())!;
                AssignmentReports result = new AssignmentReports { Assignment = assignment };
                foreach (Submission submission in JsonStorage.All<Submission>(data))
                {
                    if (submission.Assignment != assignment)
                    {
                        continue;
                    }

                    BuildReport? found = null;
                    foreach (BuildReport report in reports)
                    {
                        if (report.SubmissionId == submission.Id)
                        {
                            found = report;
                            break;
                        }
                    }

                    result.Submissions.Add(new SubmissionResult { Submission = submission, Report = found });
                    result.Total++;
                    if (found == null)
                    {
                        result.Pending++;
                    }
                    else if (found.Success)
                    {
                        result.Passed++;
                    }
                    else
                    {
                        result.Failed++;
                    }
                }

                return Results.Ok(result);
            }
            catch (HttpRequestException exception)
            {
                return ServiceError.Reply("Analyze", exception);
            }
            catch (TaskCanceledException exception)
            {
                return ServiceError.Reply("Analyze", exception);
            }
        }
    }
}
