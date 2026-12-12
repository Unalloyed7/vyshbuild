using VyshBuild;

namespace Store
{
    internal static class Program
    {
        private static string data = "";

        private static void Main(string[] args)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
            builder.Services.AddProblemDetails();
            data = builder.Configuration["DATA_DIR"] ?? Path.Combine(Path.GetTempPath(), "vyshbuild", "store");
            Directory.CreateDirectory(data);

            WebApplication app = builder.Build();
            app.UseExceptionHandler();
            app.MapGet("/health", () => Results.Ok(new { service = "store" }));
            app.MapPost("/artifacts", Save);
            app.MapGet("/artifacts/{id:guid}", Get);
            app.Run();
        }

        private static async Task<IResult> Save(HttpRequest request)
        {
            Guid id = Guid.NewGuid();
            string path = Path.Combine(data, id.ToString("N") + ".bin");
            string temporary = path + ".tmp";
            long size;
            await using (FileStream file = File.Create(temporary))
            {
                await request.Body.CopyToAsync(file, request.HttpContext.RequestAborted);
                size = file.Length;
            }

            File.Move(temporary, path);
            Artifact artifact = new Artifact { Id = id, Size = size };
            return Results.Created("/artifacts/" + id, artifact);
        }

        private static IResult Get(Guid id)
        {
            string path = Path.Combine(data, id.ToString("N") + ".bin");
            if (!File.Exists(path))
            {
                return Results.NotFound(new { error = "Артефакт не найден." });
            }

            return Results.File(path, "application/octet-stream");
        }
    }
}
