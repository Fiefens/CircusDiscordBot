using Discord;
using Discord.WebSocket;
using LLama;
using LLama.Common;

// Startup, slash command setup, and routing.
partial class Program
{
    private DiscordSocketClient _client = null!;

    static async Task Main() => await new Program().RunAsync();

    async Task RunAsync()
    {
        _client = new DiscordSocketClient(new DiscordSocketConfig
        {
            GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMembers | GatewayIntents.GuildMessages | GatewayIntents.MessageContent
        });

        _client.Log += OnLog;
        _client.Ready += OnReady;
        _client.UserJoined += OnUserJoined;
        _client.SlashCommandExecuted += OnSlashCommandExecuted;

        _client.MessageReceived += message =>
        {
            _ = Task.Run(() => OnMessageReceived(message));
            return Task.CompletedTask;
        };

        string token = File.ReadAllText(BotConfig.TokenPath).Trim();

        _ = Task.Run(ProcessQuestionQueueAsync);

        _modelParams = new ModelParams(BotConfig.ModelPath)
        {
            ContextSize = 4096,
            GpuLayerCount = 0
        };
        _llamaWeights = LLamaWeights.LoadFromFile(_modelParams);

        await _client.LoginAsync(TokenType.Bot, token);
        await _client.StartAsync();
        await Task.Delay(-1);
    }

    Task OnLog(LogMessage msg)
    {
        Console.WriteLine(msg.ToString());
        return Task.CompletedTask;
    }

    async Task OnReady()
    {
        Console.WriteLine($"Logged in as {_client.CurrentUser.Username}!");

        var commands = new List<ApplicationCommandProperties>
        {
            new SlashCommandBuilder().WithName("whalecon").WithDescription("Initiate Whale Con.").Build(),
            new SlashCommandBuilder().WithName("games").WithDescription("Whale Con Games.").Build(),
            new SlashCommandBuilder().WithName("learn").WithDescription("Learn about whales.").Build(),
            new SlashCommandBuilder().WithName("learn_what_we_do_for_the_whales").WithDescription("What do we do for the whales.").Build(),
            new SlashCommandBuilder().WithName("donate").WithDescription("Donate to the whales.").Build(),
            new SlashCommandBuilder().WithName("dodge_the_trash").WithDescription("Play Dodge the Trash.").Build(),
            new SlashCommandBuilder().WithName("dress_up_whales").WithDescription("Dress up whales.").Build(),
            new SlashCommandBuilder().WithName("terminate").WithDescription("Force stop the bot.").Build(),
            new SlashCommandBuilder().WithName("pardon").WithDescription("Pardon a user from timeout.")
                .AddOption("user", ApplicationCommandOptionType.User, "The user to pardon", isRequired: true).Build(),
            new SlashCommandBuilder().WithName("jail").WithDescription("Put a user in a timeout channel.")
                .AddOption("user", ApplicationCommandOptionType.User, "The user to timeout", isRequired: true)
                .AddOption("minutes", ApplicationCommandOptionType.Integer, "Duration in minutes", isRequired: true).Build(),
            new SlashCommandBuilder().WithName("scheduleannouncement").WithDescription("Schedule a daily announcement.")
                .AddOption("text", ApplicationCommandOptionType.String, "The announcement text", isRequired: true)
                .AddOption("time", ApplicationCommandOptionType.String, "Military time HH:MM (e.g. 09:00)", isRequired: true).Build(),
            new SlashCommandBuilder().WithName("purgeannouncement").WithDescription("Remove all announcements scheduled at a given time.")
                .AddOption("time", ApplicationCommandOptionType.String, "Military time HH:MM to purge (e.g. 09:00)", isRequired: true).Build(),
        };

        foreach (var guildId in BotConfig.GuildIds)
        {
            var guild = _client.GetGuild(guildId);
            if (guild != null)
                await _client.Rest.BulkOverwriteGuildCommands(commands.ToArray(), guildId);
        }

        await AssignMemberRolesOnce();
        await LoadAndStartSavedAnnouncements();
    }

    // gives everyone already in the server the member role, the first time the bot runs
    async Task AssignMemberRolesOnce()
    {
        if (!File.Exists(BotConfig.RolesAssignedPath))
        {
            foreach (var guild in _client.Guilds)
            {
                var saneRole = guild.GetRole(BotConfig.MemberRoleId);
                if (saneRole == null) { Console.WriteLine($"[SHOBE] Sane role not found in guild {guild.Name}"); continue; }

                await guild.DownloadUsersAsync();
                Console.WriteLine($"[SHOBE] Assigning sane role to {guild.Users.Count} users in {guild.Name}");

                foreach (var member in guild.Users)
                {
                    if (member.IsBot) continue;
                    if (member.Roles.Any(r => r.Id == BotConfig.MemberRoleId)) continue;
                    try { await member.AddRoleAsync(saneRole); await Task.Delay(500); }
                    catch (Discord.Net.HttpException ex)
                    { Console.WriteLine($"[SHOBE] Failed to add role to {member.Username}: {ex.HttpCode} - {ex.Reason}"); }
                }
            }
            await File.WriteAllTextAsync(BotConfig.RolesAssignedPath, "shobe is cool");
            Console.WriteLine("[SHOBE] Done. File written.");
        }
    }

    async Task OnUserJoined(SocketGuildUser user)
    {
        var saneRole = user.Guild.GetRole(BotConfig.MemberRoleId);
        if (saneRole != null)
            try { await user.AddRoleAsync(saneRole); } catch { }

        var channel = user.Guild.SystemChannel;
        if (channel != null)
            await channel.SendMessageAsync($"Well well well, if it isn't {user.DisplayName}...");
    }

    async Task OnSlashCommandExecuted(SocketSlashCommand command)
    {
        switch (command.CommandName)
        {
            case "whalecon": await HandleWhaleCon(command); break;
            case "games": await HandleGames(command); break;
            case "learn": await HandleLearn(command); break;
            case "learn_what_we_do_for_the_whales": await command.RespondAsync("Under Construction Check Back Later"); break;
            case "donate": await HandleDonate(command); break;
            case "dodge_the_trash": await HandleDodgeTheTrash(command); break;
            case "pardon": await HandlePardon(command); break;
            case "dress_up_whales": await HandleDressUpWhales(command); break;
            case "jail": await HandleJail(command); break;
            case "scheduleannouncement": await HandleScheduleAnnouncement(command); break;
            case "purgeannouncement": await HandlePurgeAnnouncement(command); break;
            case "terminate":
                if (command.User.Id == BotConfig.OwnerId)
                {
                    await command.RespondAsync("Terminating.");
                    await _client.LogoutAsync();
                    Environment.Exit(0);
                }
                else { await command.RespondAsync("no"); }
                break;
        }
    }
}
