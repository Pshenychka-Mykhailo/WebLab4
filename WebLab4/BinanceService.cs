using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace WebLab4.Services;

public class BinanceService : BackgroundService
{
    private readonly ILogger<BinanceService> _logger;
    private readonly string _binanceUrl = "wss://stream.binance.com:9443/ws/btcusdt@trade/ethusdt@trade/solusdt@trade/bnbusdt@trade";

    public event Action<BinancePriceUpdate>? OnPriceUpdate;

    public BinanceService(ILogger<BinanceService> logger)
    {
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var client = new ClientWebSocket();
                await client.ConnectAsync(new Uri(_binanceUrl), stoppingToken);
                _logger.LogInformation("Connected to Binance WebSocket.");

                var buffer = new byte[1024 * 4];
                while (client.State == WebSocketState.Open && !stoppingToken.IsCancellationRequested)
                {
                    var result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), stoppingToken);
                    if (result.MessageType == WebSocketMessageType.Close) break;

                    var json = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("s", out var symbolProp) && root.TryGetProperty("p", out var priceProp))
                    {
                        var update = new BinancePriceUpdate
                        {
                            Symbol = symbolProp.GetString() ?? "",
                            Price = priceProp.GetString() ?? ""
                        };
                        OnPriceUpdate?.Invoke(update);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Binance WebSocket error. Reconnecting...");
                await Task.Delay(5000, stoppingToken);
            }
        }
    }
}

public class BinancePriceUpdate
{
    public string Symbol { get; set; } = "";
    public string Price { get; set; } = "";
}
