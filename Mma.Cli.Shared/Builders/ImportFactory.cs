using Mma.Cli.Shared.Exceptions;
using Mma.Cli.Shared.Helpers;

using System.Net;
using System.Net.Http.Json;

namespace Mma.Cli.Shared.Builders
{
    public class ImportFactory
    {
        public string SolutionPath { get; private set; } = "";
        public string SolutionName { get; private set; } = "";
        public string ProjectsPath { get; private set; } = "";
        public string BaseUrl { get; private set; } = DefaultBaseUrl;
        public string? Token { get; private set; }

        private const string DefaultBaseUrl = "http://127.0.0.1:5080";

        public ImportFactory()
        {
        }

        public static ImportFactory New(string[] args)
        {
            if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]) || args[1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new MmaCliException(
                    "invalid_arguments",
                    "Import command requires a solution path. Usage: mma import <SolutionPath> [--port <port>] [--url <baseUrl>] [--token <token>]",
                    exitCode: 2);
            }

            var baseUrl = DefaultBaseUrl;
            string? token = Environment.GetEnvironmentVariable("MMA_UI_TOKEN");

            for (int i = 2; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--port":
                    case "-p":
                        if (i + 1 >= args.Length || !int.TryParse(args[++i], out var port) || port is < 1 or > 65535)
                        {
                            throw new MmaCliException("invalid_port", "Invalid --port value. Expected 1-65535.", exitCode: 2);
                        }
                        baseUrl = $"http://127.0.0.1:{port}";
                        break;
                    case "--url":
                        if (i + 1 >= args.Length || !Uri.TryCreate(args[++i], UriKind.Absolute, out var uri))
                        {
                            throw new MmaCliException("invalid_option", "Invalid --url value. Expected an absolute HTTP/HTTPS URL.", exitCode: 2);
                        }
                        baseUrl = uri.GetLeftPart(UriPartial.Authority);
                        break;
                    case "--token":
                        if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[++i]))
                        {
                            throw new MmaCliException("invalid_option", "Option --token requires a value.", exitCode: 2);
                        }
                        token = args[i];
                        break;
                    default:
                        throw new MmaCliException("invalid_option", $"Unknown option '{args[i]}' for import command.", exitCode: 2);
                }
            }

            var factory = new ImportFactory
            {
                SolutionPath = Path.GetFullPath(args[1]),
                BaseUrl = baseUrl.TrimEnd('/'),
                Token = string.IsNullOrWhiteSpace(token) ? null : token.Trim(),
            };

            (factory.SolutionName, factory.ProjectsPath) = BuildHelper.CheckSolutionPath(factory.SolutionPath);

            return factory;
        }

        public ImportFactory Import(HttpClient? httpClient = null) =>
            ImportAsync(httpClient).GetAwaiter().GetResult();

        public async Task<ImportFactory> ImportAsync(HttpClient? httpClient = null, CancellationToken cancellationToken = default)
        {
            var ownedClient = httpClient is null;
            HttpClient client;

            if (ownedClient)
            {
                var cookies = new CookieContainer();
                var handler = new HttpClientHandler
                {
                    UseCookies = true,
                    CookieContainer = cookies,
                };
                client = new HttpClient(handler)
                {
                    BaseAddress = new Uri(BaseUrl + "/"),
                    Timeout = TimeSpan.FromSeconds(15),
                };
            }
            else
            {
                client = httpClient!;
            }

            try
            {
                var originUri = client.BaseAddress ?? new Uri(BaseUrl + "/");
                var origin = originUri.GetLeftPart(UriPartial.Authority);
                var hostHeader = originUri.IsDefaultPort ? originUri.Host : $"{originUri.Host}:{originUri.Port}";

                string? sessionCookieHeader = null;

                if (!string.IsNullOrWhiteSpace(Token))
                {
                    using var exchangeReq = new HttpRequestMessage(HttpMethod.Post, "api/session/exchange")
                    {
                        Content = JsonContent.Create(new { token = Token }),
                    };
                    exchangeReq.Headers.TryAddWithoutValidation("Origin", origin);
                    exchangeReq.Headers.Host = hostHeader;

                    using var exchangeResp = await client.SendAsync(exchangeReq, cancellationToken);
                    if (!exchangeResp.IsSuccessStatusCode)
                    {
                        throw new MmaCliException(
                            "import_failed",
                            $"Failed to authenticate with MMA CLI Studio ({(int)exchangeResp.StatusCode} {exchangeResp.StatusCode}). Check --token.",
                            exitCode: 1);
                    }

                    if (!ownedClient && exchangeResp.Headers.TryGetValues("Set-Cookie", out var setCookies))
                    {
                        var pairs = setCookies
                            .Select(c => c.Split(';', 2)[0].Trim())
                            .Where(c => !string.IsNullOrWhiteSpace(c));
                        sessionCookieHeader = string.Join("; ", pairs);
                    }
                }

                using var importReq = new HttpRequestMessage(HttpMethod.Post, "api/projects/import")
                {
                    Content = JsonContent.Create(new { solutionPath = SolutionPath }),
                };
                importReq.Headers.TryAddWithoutValidation("Origin", origin);
                importReq.Headers.Host = hostHeader;
                if (!string.IsNullOrWhiteSpace(sessionCookieHeader))
                {
                    importReq.Headers.TryAddWithoutValidation("Cookie", sessionCookieHeader);
                }

                using var response = await client.SendAsync(importReq, cancellationToken);
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                    var hint = response.StatusCode == HttpStatusCode.Unauthorized
                        ? " Provide --token <token> (or set MMA_UI_TOKEN) when Studio session auth is enabled."
                        : string.Empty;
                    throw new MmaCliException(
                        "import_failed",
                        $"Failed to import project ({(int)response.StatusCode} {response.StatusCode}): {detail}{hint}",
                        exitCode: 1);
                }

                Output.Success("Project has been imported successfully");
                return this;
            }
            catch (MmaCliException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new MmaCliException(
                    "import_failed",
                    $"Failed to import project against '{BaseUrl}': {ex.Message}",
                    exitCode: 1,
                    ex);
            }
            finally
            {
                if (ownedClient)
                {
                    client.Dispose();
                }
            }
        }
    }
}
