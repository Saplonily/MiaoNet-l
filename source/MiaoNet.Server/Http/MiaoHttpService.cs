using System.Collections.Specialized;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MiaoNet.Server;

internal sealed partial class MiaoHttpService : BackgroundService
{
    private delegate Task RequestHandler(NameValueCollection query, HttpListenerContext context);

    private readonly ILogger<MiaoHttpService> logger;
    private readonly IServerAdministration administration;
    private readonly MiaoMetricsService miaoMetricsService;
    private readonly MinecraftBridgeService minecraftBridgeService;
    private readonly AdminLogBuffer adminLogBuffer;
    private readonly AdminChatBuffer adminChatBuffer;
    private readonly AdminMetricsSampler adminMetricsSampler;
    private readonly HttpListener httpListener;
    private readonly Dictionary<string, RequestHandler> requestHandlers;

    private readonly string apiToken;
    private readonly AdminPanelOptions adminOptions;
    private readonly AdminSessionStore? adminSessionStore;
    private readonly HttpClient? adminHttpClient;
    private readonly CancellationTokenSource serviceStopping = new();

    private readonly JsonSerializerOptions jsonSerializerOptions;

    public MiaoHttpService(
        ILogger<MiaoHttpService> logger,
        IOptions<HttpOptions> options,
        IServerAdministration administration,
        MiaoMetricsService miaoMetricsService,
        MinecraftBridgeService minecraftBridgeService,
        AdminLogBuffer adminLogBuffer,
        AdminChatBuffer adminChatBuffer,
        AdminMetricsSampler adminMetricsSampler
    )
    {
        this.logger = logger;
        this.administration = administration;
        this.miaoMetricsService = miaoMetricsService;
        this.minecraftBridgeService = minecraftBridgeService;
        this.adminLogBuffer = adminLogBuffer;
        this.adminChatBuffer = adminChatBuffer;
        this.adminMetricsSampler = adminMetricsSampler;
        httpListener = new();
        httpListener.Prefixes.Add(options.Value.ListenerPrefix);

        apiToken = options.Value.ApiToken;
        adminOptions = options.Value.AdminPanel;
        if (adminOptions.Enabled)
        {
            adminSessionStore = new AdminSessionStore(TimeSpan.FromHours(adminOptions.SessionHours));
            adminHttpClient = new HttpClient
            {
                BaseAddress = new Uri(adminOptions.ForumBaseUrl.TrimEnd('/') + "/")
            };
            adminHttpClient.DefaultRequestHeaders.Add("User-Agent", "MiaoNet.Server.AdminPanel");
        }

        jsonSerializerOptions = new()
        {
            PropertyNameCaseInsensitive = true,
#if DEBUG
            WriteIndented = true
#endif
        };

        requestHandlers = new()
        {
            ["/status"] = Status,
            ["/player"] = Player,
            ["/announce"] = Announce,
            ["/gc"] = DoGC,
            ["/tickrate"] = TickRate,
            ["/metrics"] = GetMetrics
        };
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        httpListener.Start();
        logger.LogInformation(AppEvents.Http, "HttpListener started, listening on {ps}.", string.Join(';', httpListener.Prefixes));

        if (string.IsNullOrEmpty(apiToken))
        {
            logger.LogWarning(
                AppEvents.Http,
                "MiaoServer:Http:ApiToken is not configured; mutating HTTP endpoints (DELETE /player, /announce, PUT /tickrate, /gc) are unprotected."
            );
        }
        if (adminOptions.Enabled)
        {
            if (string.IsNullOrEmpty(adminOptions.ClientID) || string.IsNullOrEmpty(adminOptions.ClientSecret))
            {
                logger.LogWarning(
                    AppEvents.Http,
                    "Admin panel is enabled but MiaoServer:Http:AdminPanel ClientID/ClientSecret is not configured; OAuth login will fail."
                );
            }
            logger.LogInformation(AppEvents.Http, "Admin panel is enabled on /admin, forum: {forum}.", adminOptions.ForumBaseUrl);
            if (adminOptions.DebugSkipAuth)
            {
                logger.LogWarning(
                    AppEvents.Http,
                    "Admin panel DebugSkipAuth is ON: OAuth login is bypassed and every visitor is treated as admin. Do NOT expose this listener publicly."
                );
            }
        }

        return base.StartAsync(cancellationToken);
    }

    protected async override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await httpListener.GetContextAsync();
            }
            catch (HttpListenerException e)
            when (e.ErrorCode == 995)
            {
                break;
            }
            catch (ObjectDisposedException e)
            when (e.ObjectName == "listener")
            {
                break;
            }
            // dispatch each connection to its own task so one slow request
            // never blocks the accept loop (admin page polls frequently)
            _ = ProcessConnectionAsync(context);
        }
    }

    private async Task ProcessConnectionAsync(HttpListenerContext context)
    {
        try
        {
            try
            {
                Uri? uri = context.Request.Url;
                if (uri is null)
                {
                    context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                    return;
                }

                string path = uri.AbsolutePath;
                NameValueCollection query = HttpUtility.ParseQueryString(uri.Query);

                if (path == "/admin" || path.StartsWith("/admin/", StringComparison.Ordinal))
                    await HandleAdminRequestAsync(path, query, context);
                else if (path == "/ws/minecraft")
                    await HandleMinecraftBridgeRequestAsync(query, context);
                else if (!requestHandlers.TryGetValue(path, out var handler))
                    context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                else if (!CheckApiToken(path, context))
                    await WriteJsonAsync(context, (int)HttpStatusCode.Unauthorized, new { error = "Missing or invalid X-Api-Token header." });
                else
                    await handler(query, context);
            }
            catch (Exception e)
            {
                logger.LogError(AppEvents.Http, e, "Error while handling request \"{url}\" from {ep}.", context.Request.RawUrl, context.Request.RemoteEndPoint);
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            }
            finally
            {
                context.Response.Close();
            }
        }
        catch (Exception e)
        {
            logger.LogError(AppEvents.Http, e, "Failed to finish request \"{url}\".", context.Request.RawUrl);
        }
    }

    private bool CheckApiToken(string path, HttpListenerContext context)
    {
        // only mutating endpoints are protected; /status and /metrics stay public
        bool isProtected = path is "/player" or "/gc" or "/announce" or "/tickrate";
        if (!isProtected)
            return true;
        // not configured: leave unprotected (a warning was logged at startup)
        if (string.IsNullOrEmpty(apiToken))
            return true;

        string? token = context.Request.Headers["X-Api-Token"];
        if (token is null)
            return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(token),
            Encoding.UTF8.GetBytes(apiToken)
        );
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        serviceStopping.Cancel();
        httpListener.Stop();

        return base.StopAsync(cancellationToken);
    }
}
