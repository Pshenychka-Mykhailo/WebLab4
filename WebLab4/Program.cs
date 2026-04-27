using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using System.Security.Claims;
using System.Net.WebSockets;
using Google.Protobuf;
using BinanceStream;
using WebLab4.Services;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

var builder = WebApplication.CreateBuilder(args);

// Configuration
var casdoorAuthority = "http://casdoor:8000";
var publicAuthority = "https://localhost:8443";
var clientId = "c7906f41e10856ea5492";
var clientSecret = "260e8f2881a6eda3228da89c98ee48722185c278";

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
})
.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options => {
    options.Cookie.Name = "auth_token";
})
.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
{
    options.Authority = casdoorAuthority;
    options.MetadataAddress = $"{casdoorAuthority}/.well-known/openid-configuration";
    options.RequireHttpsMetadata = false;
    
    options.ClientId = clientId;
    options.ClientSecret = clientSecret;
    options.ResponseType = OpenIdConnectResponseType.Code;
    
    options.SaveTokens = true;
    options.GetClaimsFromUserInfoEndpoint = true;
    
    options.ClaimActions.MapAll();
    
    options.Scope.Add("profile");
    options.Scope.Add("email");
    
    options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
    {
        ValidateIssuer = false, // Disable issuer validation because of Docker/Nginx mismatch
        NameClaimType = "name",
        RoleClaimType = "role"
    };

    options.Events = new OpenIdConnectEvents
    {
        OnRedirectToIdentityProvider = context =>
        {
            context.ProtocolMessage.IssuerAddress = context.ProtocolMessage.IssuerAddress.Replace(casdoorAuthority, publicAuthority);
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddSingleton<BinanceService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<BinanceService>());

var app = builder.Build();

app.UseDefaultFiles();

var provider = new FileExtensionContentTypeProvider();
provider.Mappings[".proto"] = "text/plain";

app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = provider
});

app.UseAuthentication();
app.UseAuthorization();
app.UseWebSockets();

app.MapGet("/login", (HttpContext context) =>
{
    return Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, new[] { OpenIdConnectDefaults.AuthenticationScheme });
});

app.MapGet("/user-info", (ClaimsPrincipal user) =>
{
    if (user.Identity?.IsAuthenticated == true)
    {
        return Results.Ok(new
        {
            Name = user.Identity.Name,
            Claims = user.Claims.Select(c => new { c.Type, c.Value }).ToList()
        });
    }
    return Results.Unauthorized();
});

app.MapGet("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme);
    return Results.Redirect("/");
});

app.Map("/ws", async (HttpContext context, BinanceService binanceService) =>
{
    if (context.WebSockets.IsWebSocketRequest)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
        var subscriptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        
        // Subscribe to Binance updates
        Action<BinancePriceUpdate> handler = async (update) =>
        {
            if (subscriptions.Contains(update.Symbol) && webSocket.State == WebSocketState.Open)
            {
                var msg = new WsMessage
                {
                    Update = new PriceUpdate
                    {
                        Symbol = update.Symbol,
                        Price = update.Price
                    }
                };
                var bytes = msg.ToByteArray();
                try {
                    await webSocket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Binary, true, CancellationToken.None);
                } catch { /* Handle disconnection */ }
            }
        };

        binanceService.OnPriceUpdate += handler;

        try
        {
            var buffer = new byte[1024 * 4];
            while (webSocket.State == WebSocketState.Open)
            {
                var result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close) break;

                // Handle SubscribeRequest
                try
                {
                    var incoming = WsMessage.Parser.ParseFrom(buffer, 0, result.Count);
                    if (incoming.ContentCase == WsMessage.ContentOneofCase.Subscribe)
                    {
                        foreach (var sym in incoming.Subscribe.Symbols)
                        {
                            subscriptions.Add(sym);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing Protobuf: {ex.Message}");
                }
            }
        }
        finally
        {
            binanceService.OnPriceUpdate -= handler;
            if (webSocket.State != WebSocketState.Closed && webSocket.State != WebSocketState.Aborted)
            {
                await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
            }
        }
    }
    else
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
    }
});

app.Run();
