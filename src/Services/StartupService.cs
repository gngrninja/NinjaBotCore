using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace NinjaBotCore.Services
{
    public class StartupService
    {
        private readonly DiscordShardedClient _discord;
        private readonly IConfigurationRoot _config;
        private readonly IServiceProvider _services;
        private readonly ILogger<StartupService> _logger;
        private readonly WowStaticDataService _wowStaticData;

        // Shard readiness tracking
        private int _readyShards = 0;
        private readonly TaskCompletionSource<bool> _allShardsReady = new();

        public Task AllShardsReady => _allShardsReady.Task;

        public StartupService(IServiceProvider services)
        {
            _services = services;
            _config = _services.GetRequiredService<IConfigurationRoot>();
            _discord = _services.GetRequiredService<DiscordShardedClient>();
            _logger = _services.GetRequiredService<ILogger<StartupService>>();

            // Initialize WowStaticDataService to start background update tasks
            _wowStaticData = _services.GetRequiredService<WowStaticDataService>();
            _logger.LogInformation("WowStaticDataService initialized with background update tasks");

            // Subscribe to shard events for monitoring
            _discord.ShardReady += OnShardReady;
            _discord.ShardConnected += OnShardConnected;
            _discord.ShardDisconnected += OnShardDisconnected;
        }

        private Task OnShardConnected(DiscordSocketClient shard)
        {
            _logger.LogInformation("Shard {ShardId} connected to gateway", shard.ShardId);
            return Task.CompletedTask;
        }

        /// <summary>How long a shard may stay disconnected before it is an error and not a blip.</summary>
        internal static readonly TimeSpan ReconnectGrace = TimeSpan.FromMinutes(2);

        /// <summary>
        /// A disconnect on its own is routine: Discord asks each shard to reconnect several times a day
        /// and Discord.Net reconnects by itself. Logged as errors, those lines were most of the bot's
        /// error count and could set off the error alert. The error is kept for a shard that stays down.
        /// </summary>
        internal static LogLevel DisconnectLevel(Exception exception) =>
            exception is GatewayReconnectException ? LogLevel.Information : LogLevel.Warning;

        private Task OnShardDisconnected(Exception exception, DiscordSocketClient shard)
        {
            _logger.Log(DisconnectLevel(exception), "Shard {ShardId} disconnected: {Error}",
                shard.ShardId, exception?.Message ?? "Unknown reason");
            _ = ReportIfStillDownAsync(shard);
            return Task.CompletedTask;
        }

        private async Task ReportIfStillDownAsync(DiscordSocketClient shard)
        {
            try
            {
                await Task.Delay(ReconnectGrace);
                if (shard.ConnectionState != ConnectionState.Connected)
                {
                    _logger.LogError("Shard {ShardId} has not reconnected {Minutes} minutes after a disconnect (state: {State})",
                        shard.ShardId, ReconnectGrace.TotalMinutes, shard.ConnectionState);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not check whether shard {ShardId} reconnected", shard.ShardId);
            }
        }

        private Task OnShardReady(DiscordSocketClient shard)
        {
            var readyCount = Interlocked.Increment(ref _readyShards);
            _logger.LogInformation("Shard {ShardId} ready ({ReadyCount}/{TotalCount})",
                shard.ShardId, readyCount, _discord.Shards.Count);

            if (readyCount == _discord.Shards.Count)
            {
                _logger.LogInformation("✅ All {TotalCount} shards ready - guilds are now accessible", _discord.Shards.Count);
                _allShardsReady.TrySetResult(true);
            }

            return Task.CompletedTask;
        }

        public async Task StartAsync()
        {
            string discordToken = _config["Token"]; 
            if (string.IsNullOrWhiteSpace(discordToken))
            {
                throw new Exception("Token missing from config.json! Please enter your token there (root directory)");
            }

            await _discord.LoginAsync(TokenType.Bot, discordToken);
            await _discord.StartAsync();
        }
    }
}