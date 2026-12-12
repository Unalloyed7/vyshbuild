using System.Text.Json;

namespace VyshBuild
{
    public sealed class Artifact
    {
        public Guid Id { get; set; }
        public long Size { get; set; }
    }

    public sealed class Submission
    {
        public Guid Id { get; set; }
        public string Student { get; set; } = "";
        public string Assignment { get; set; } = "";
        public string FileName { get; set; } = "";
        public Guid ArtifactId { get; set; }
        public DateTimeOffset SubmittedAt { get; set; }
        public string Status { get; set; } = "stored";
    }

    public sealed class AnalysisRequest
    {
        public Guid SubmissionId { get; set; }
        public Guid ArtifactId { get; set; }
        public string Student { get; set; } = "";
        public string Assignment { get; set; } = "";
        public string FileName { get; set; } = "";
    }

    public sealed class BuildReport
    {
        public Guid SubmissionId { get; set; }
        public Guid ArtifactId { get; set; }
        public string Student { get; set; } = "";
        public string Assignment { get; set; } = "";
        public string FileName { get; set; } = "";
        public DateTimeOffset CheckedAt { get; set; }
        public string Status { get; set; } = "";
        public bool Success { get; set; }
        public long Size { get; set; }
        public string Details { get; set; } = "";
    }

    public sealed class SubmissionResult
    {
        public Submission Submission { get; set; } = new Submission();
        public BuildReport? Report { get; set; }
        public string Status => Report == null ? Submission.Status : Report.Status;
    }

    public sealed class AssignmentReports
    {
        public string Assignment { get; set; } = "";
        public int Total { get; set; }
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int Pending { get; set; }
        public List<SubmissionResult> Submissions { get; set; } = new List<SubmissionResult>();
    }

    public static class JsonStorage
    {
        private static readonly JsonSerializerOptions options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        public static void Save<T>(string directory, Guid id, T value)
        {
            string path = Path.Combine(directory, id.ToString("N") + ".json");
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, options));
            File.Move(temporary, path, true);
        }

        public static T? Get<T>(string directory, Guid id) where T : class
        {
            string path = Path.Combine(directory, id.ToString("N") + ".json");
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), options);
        }

        public static List<T> All<T>(string directory) where T : class
        {
            List<T> result = new List<T>();
            foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
            {
                T? value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), options);
                if (value != null)
                {
                    result.Add(value);
                }
            }

            return result;
        }
    }

    public static class ServiceError
    {
        public static IResult Reply(string service, Exception exception, Guid? submissionId = null)
        {
            int status = 503;
            string error = service + " недоступен или не смог выполнить запрос.";
            if (exception is TaskCanceledException)
            {
                status = 504;
                error = service + " не ответил за 5 секунд.";
            }

            return Results.Json(new { error, submissionId }, statusCode: status);
        }
    }
}
