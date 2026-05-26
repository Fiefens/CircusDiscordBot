using Discord;
using Discord.Rest;
using Discord.WebSocket;
using LLama;
using LLama.Abstractions;
using LLama.Common;
using LLama.Sampling;
using SkiaSharp;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

class Program
{
    private readonly Channel<SocketMessage> _questionQueue = Channel.CreateUnbounded<SocketMessage>();
    private DiscordSocketClient _client;
    private const string WHALE_ASSETS = @"C:\Users\maxpi\OneDrive\Desktop\whale con dress";
    private static readonly Dictionary<string, SKColor> ColorMap = new()
    {
        { "pink",   new SKColor(255, 105, 180) },
        { "yellow", new SKColor(255, 215,   0) },
        { "blue",   new SKColor(30,  144, 255) },
    };
    private static ModelParams? _modelParams; // add this field
    static async Task Main() => await new Program().RunAsync();
    private readonly Dictionary<ulong, CancellationTokenSource> _activeTimeouts = new();

    private static LLamaWeights? _llamaWeights;

    // ── Scheduled announcements ───────────────────────────────────────────────
    private const ulong ANNOUNCE_CHANNEL_ID = 1493362718986469457UL;
    private readonly Dictionary<string, CancellationTokenSource> _announcementTimers = new(); // key = "HH:MM|text"
    private string AnnouncementsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ScheduledAnnouncements.json");

    private record ScheduledAnnouncement(string Time, string Text); // Time = "HH:MM"

    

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

        string token = File.ReadAllText(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "token.txt")
        ).Trim();

        _ = Task.Run(ProcessQuestionQueueAsync);

        _modelParams = new ModelParams(@"C:\Users\maxpi\llama-3.2-3b-instruct-q4_k_m.gguf")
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

        ulong[] guildIds = { 873004830652788776, 1492987864902930472 };
        foreach (var guildId in guildIds)
        {
            var guild = _client.GetGuild(guildId);
            if (guild != null)
                await _client.Rest.BulkOverwriteGuildCommands(commands.ToArray(), guildId);
        }

        // ── Sane role check on bootup ──────────────────────────────────────────
        string shobePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SHOBEISCOOL.txt");

        if (!File.Exists(shobePath))
        {
            const ulong SANE_ROLE_ID = 1498513330611159081;
            foreach (var guild in _client.Guilds)
            {
                var saneRole = guild.GetRole(SANE_ROLE_ID);
                if (saneRole == null) { Console.WriteLine($"[SHOBE] Sane role not found in guild {guild.Name}"); continue; }

                await guild.DownloadUsersAsync();
                Console.WriteLine($"[SHOBE] Assigning sane role to {guild.Users.Count} users in {guild.Name}");

                foreach (var member in guild.Users)
                {
                    if (member.IsBot) continue;
                    if (member.Roles.Any(r => r.Id == SANE_ROLE_ID)) continue;
                    try { await member.AddRoleAsync(saneRole); await Task.Delay(500); }
                    catch (Discord.Net.HttpException ex)
                    { Console.WriteLine($"[SHOBE] Failed to add role to {member.Username}: {ex.HttpCode} - {ex.Reason}"); }
                }
            }
            await File.WriteAllTextAsync(shobePath, "shobe is cool");
            Console.WriteLine("[SHOBE] Done. File written.");
        }

        await LoadAndStartSavedAnnouncements();
    }

    private static async Task<bool> IsQuestionAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        Console.WriteLine($"[QUESTION] Evaluating: \"{text}\"");

        await _llamaSemaphore.WaitAsync();
        try
        {
            using var context = _llamaWeights!.CreateContext(_modelParams!);
            var executor = new InteractiveExecutor(context);

            
            
            
            var prompt = $"""
<|start_header_id|>system<|end_header_id|>
You are a strict YES/NO classifier. Determine if the input text is a GENUINE QUESTION — meaning the author wants a response, answer, or reaction from someone else.

DEFINITION OF A QUESTION:
- The author is seeking information, a decision, a recommendation, confirmation, or a response
- Does NOT require a question mark
- Can be informal, grammatically broken, or use slang
- Can imply a question through tone or context (e.g. "anyone seen this?")
- Rhetorical questions that clearly expect a response count

NOT A QUESTION:
- Statements, opinions, or observations — even if they end with "?"
- Sharing news, updates, or personal experiences
- Declarations, announcements, or commands
- Expressions of emotion, enthusiasm, or frustration
- Sarcasm or rhetorical remarks that expect NO actual reply
- Trailing "?" used for dramatic emphasis, not inquiry

TRICKY RULES:
- "i could eat X" = NOT a question (preference statement)
- "i would do X" = NOT a question (hypothetical statement)
- "X is so good" = NOT a question
- "X be like Y" = NOT a question (observation)
- "does X do Y" = YES (genuine inquiry)
- "is X good" = YES (seeking opinion)
- "anyone X?" = YES (seeking response)
- "who/what/when/where/why/how + verb" = almost always YES
- Ending in "right?" or "yeah?" = YES (seeking confirmation)
- "i wonder if X" = NOT a question (self-reflection, no response expected)
- "imagine if X" = NOT a question
- "wish X were Y" = NOT a question

EXAMPLES — NOT A QUESTION (answer NO):
"i ate a popsicle today?" → NO
"the sky is blue?" → NO
"i went to the store today" → NO
"just wanted to say hi" → NO
"i like shibas" → NO
"ella is such a good mod" → NO
"i could eat pizza on saturday" → NO
"that movie was so good" → NO
"bro i love this song" → NO
"i would totally live there" → NO
"lmao this is wild" → NO
"omg same" → NO
"that's so funny" → NO
"i cant believe they did that" → NO
"rip to him honestly" → NO
"nah that aint it" → NO
"i miss when the server was active" → NO
"she really said that huh" → NO
"he really said nothing and left" → NO
"that's actually so true" → NO
"i wish it was friday" → NO
"imagine having to do that every day" → NO
"i feel like pizza tonight" → NO
"feels like it's been forever" → NO
"lowkey been tired all week" → NO
"i wonder if they'll ever fix it" → NO
"i wonder what its like there" → NO
"wish the weather was better" → NO
"this whole situation is a mess" → NO
"anyway moving on" → NO
"not me staying up until 3am again" → NO
"these prices are insane" → NO
"bro no way" → NO
"they really dropped that out of nowhere" → NO
"today was rough" → NO
"just got home finally" → NO
"this game is broken lol" → NO
"honestly could go either way" → NO
"apparently they changed it" → NO
"that patch ruined everything" → NO
"the old version was better" → NO
"everyone is saying that now" → NO
"she be on that grind" → NO
"he definitely did it on purpose" → NO
"nobody tells me anything" → NO
"i swear this happens every time" → NO
"some people just don't get it" → NO
"not gonna lie kind of disappointing" → NO
"at least it's almost the weekend" → NO
"so much for that plan" → NO
"well that escalated quickly" → NO
"gonna log off for a bit" → NO
"back at it again" → NO
"took long enough" → NO
"saw this coming honestly" → NO
"didn't expect that at all" → NO
"glad that's over" → NO
"i've seen worse" → NO
"could be better could be worse" → NO
"dude really said nothing" → NO
"literally no one asked" → NO
"as if that would work" → NO
"that's one way to put it" → NO
"not the worst idea" → NO
"my dog did the funniest thing" → NO
"that update broke my whole setup" → NO
"i've been saying this for months" → NO
"anyway it is what it is" → NO
"nobody ever listens" → NO
"smh every single time" → NO
"i really gotta stop doing that" → NO
"completely forgot about that" → NO
"well that's unfortunate" → NO
"guess we'll find out" → NO
"nice try though" → NO
"imagine caring that much" → NO
"things were different back then" → NO
"different vibes entirely" → NO
"he walked in like he owned the place" → NO
"she handled that terribly" → NO
"they really dropped the ball" → NO
"honestly respect the commitment" → NO
"still not over it" → NO
"this is exactly what i was afraid of" → NO
"no thanks i'm good" → NO
"hard pass on that one" → NO
"we love to see it" → NO
"and just like that it was gone" → NO
"there goes that idea" → NO
"at this point i expect nothing" → NO
"just vibes today" → NO
"already tired and it's monday" → NO
"real ones remember when" → NO
"this hit different at 2am" → NO
"i really need a vacation" → NO

EXAMPLES — IS A QUESTION (answer YES):
"candy or popsicle" → YES
"where shobes at" → YES
"what time is it" → YES
"anyone know a good pizza place" → YES
"does anyone have the link" → YES
"is the event still happening" → YES
"does ella do mod stuff on weekends" → YES
"who was on earlier" → YES
"which one should i get" → YES
"is it worth it" → YES
"you seen the new episode yet" → YES
"anyone up" → YES
"yall watching the game tonight" → YES
"how long does it usually take" → YES
"what did i miss" → YES
"we still doing that tomorrow right" → YES
"is it just me or is it slow today" → YES
"anyone else having issues" → YES
"where do yall usually get that" → YES
"what happened to him" → YES
"can someone help me with this" → YES
"is this the right channel" → YES
"you think it'll come back" → YES
"who won" → YES
"did they ever fix that bug" → YES
"anyone tried it yet" → YES
"what server is everyone on now" → YES
"did something happen while i was gone" → YES
"is she still active here" → YES
"anyone know why it's down" → YES
"yall ever just feel like that" → YES
"does it work on pc too" → YES
"when does it come out" → YES
"is that still a thing" → YES
"you guys seen this" → YES
"what was that one song called" → YES
"did i miss anything important" → YES
"anyone wanna run it back" → YES
"how do yall deal with that" → YES
"she still mod here right" → YES
"is this worth watching" → YES
"we dropping tonight or nah" → YES
"anyone got a spare invite" → YES
"where were you" → YES
"you doing okay" → YES
"is that the new one" → YES
"how has nobody talked about this yet" → YES
"you heard about what happened" → YES
"should i bother" → YES
"which is better for that" → YES
"anyone know if it's still up" → YES
"what even is that" → YES
"did they announce anything" → YES
"you think he'll come back" → YES
"anyone feel like hopping on" → YES
"is this real or edited" → YES
"yall think it's worth the price" → YES
"did it work for you" → YES
"what are yall up to tonight" → YES
"has anyone heard from her" → YES
"you still playing that game" → YES
"is there a way to fix that" → YES
"you think they'll add it" → YES
"anyone know what time that starts" → YES
"can i get a second opinion" → YES
"what's the verdict on that" → YES
"did that actually happen" → YES
"anyone else notice that" → YES
"you available later" → YES
"is this the updated version" → YES
"what's going on with that situation" → YES
"is she okay" → YES
"yall know any good ones" → YES
"did we ever figure that out" → YES
"what's the move tonight" → YES
"where's the best place to get that" → YES
"is that on sale anywhere" → YES
"how does it hold up long term" → YES
"you think it's too late to join" → YES
"anyone else or just me" → YES
"can you even do that" → YES
"did they change something recently" → YES
"is the old one still available" → YES
"you know what's going on with that" → YES
"wait is that today" → YES
"how long ago was that" → YES
"yall catch that" → YES
"is it supposed to do that" → YES
"you still on" → YES
"anyone got experience with that" → YES
"what's been going on lately" → YES
"is there still time" → YES
"what would you do in that situation" → YES
"you coming or nah" → YES
"anyone else get that message" → YES
"is that confirmed" → YES
"did it end up happening" → YES
"bro you good" → YES
"where's everyone at tonight" → YES
"can we talk about this for a sec" → YES
"is that a new thing or has it always been like that" → YES
"you think they know" → YES
"what's the status on that" → YES
"did you end up going" → YES

Reply with only YES or NO.
<|eot_id|><|start_header_id|>user<|end_header_id|>
Is this a question? "{text.Trim()}"
<|eot_id|><|start_header_id|>assistant<|end_header_id|>
""";
            var sb = new StringBuilder();
            await foreach (var token in executor.InferAsync(prompt, new InferenceParams
            {
                MaxTokens = 5,
                AntiPrompts = new[] { "<|eot_id|>", "<|end_of_text|>" },
                SamplingPipeline = new GreedySamplingPipeline()
            }))
                sb.Append(token);

            string result = sb.ToString().Trim();
            bool isQuestion = result.StartsWith("YES", StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"[QUESTION] Model replied: \"{result}\" → {(isQuestion ? "IS a question" : "NOT a question")}");
            return isQuestion;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[QUESTION] Inference error: {ex.Message}");
            return false;
        }
        finally
        {
            _llamaSemaphore.Release();
        }
    }
    private static readonly SemaphoreSlim _llamaSemaphore = new SemaphoreSlim(1, 1);

    private async Task OnMessageReceived(SocketMessage message)
    {
        // Filter out bots and non-text channels immediately
        if (message.Author.IsBot || message.Channel is not ITextChannel textChannel) return;

        // Only queue if it's the specific "questions" channel
        if (textChannel.Name.Equals("questions", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"[QUEUE] Queuing message from {message.Author.Username} for evaluation.");
            await _questionQueue.Writer.WriteAsync(message);
        }
    }
    private async Task ProcessQuestionQueueAsync()
    {
        // This loop stays alive for the duration of the bot's run
        await foreach (var message in _questionQueue.Reader.ReadAllAsync())
        {
            try
            {
                // --- YOUR ORIGINAL LOGIC STARTS HERE ---
                Console.WriteLine($"[QUESTION] Evaluating message from {message.Author.Username}: \"{message.Content}\"");

                bool isQuestion = await IsQuestionAsync(message.Content);

                if (!isQuestion)
                {
                    Console.WriteLine($"[QUESTION] Deleting non-question from {message.Author.Username}");

                    string userContent = message.Content;
                    if (userContent.Length > 100) userContent = userContent.Substring(0, 97) + "...";

                    await message.DeleteAsync();

                    var dmChannel = await message.Author.CreateDMChannelAsync();
                    await dmChannel.SendMessageAsync($"\"{userContent}\" does not belong in #questions");
                }
                else
                {
                    Console.WriteLine($"[QUESTION] Approved as question.");
                }
                // --- YOUR ORIGINAL LOGIC ENDS HERE ---
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[QUESTION ERROR] Failed to process message in queue: {ex.Message}");
            }
        }
    }
    // ── Announcement persistence helpers ──────────────────────────────────────

    List<ScheduledAnnouncement> ReadAnnouncementsFile()
    {
        if (!File.Exists(AnnouncementsPath)) return new();
        try
        {
            string json = File.ReadAllText(AnnouncementsPath);
            return JsonSerializer.Deserialize<List<ScheduledAnnouncement>>(json) ?? new();
        }
        catch { return new(); }
    }

    void WriteAnnouncementsFile(List<ScheduledAnnouncement> list)
    {
        string json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(AnnouncementsPath, json);
    }

    async Task LoadAndStartSavedAnnouncements()
    {
        var list = ReadAnnouncementsFile();
        foreach (var a in list)
            StartAnnouncementTimer(a.Time, a.Text);
        if (list.Count > 0)
            Console.WriteLine($"[ANNOUNCE] Restored {list.Count} scheduled announcement(s).");
        await Task.CompletedTask;
    }

    void StartAnnouncementTimer(string time, string text)
    {
        string key = $"{time}|{text}";
        if (_announcementTimers.ContainsKey(key)) return; // already running

        var cts = new CancellationTokenSource();
        _announcementTimers[key] = cts;

        _ = Task.Run(async () =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                TimeSpan delay = GetDelayUntilNextOccurrence(time);
                try
                {
                    await Task.Delay(delay, cts.Token);
                }
                catch (TaskCanceledException) { break; }

                if (cts.Token.IsCancellationRequested) break;

                try
                {
                    var channel = _client.GetChannel(ANNOUNCE_CHANNEL_ID) as ITextChannel;
                    if (channel != null)
                        await channel.SendMessageAsync(text);
                    else
                        Console.WriteLine($"[ANNOUNCE] Could not find announcement channel.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ANNOUNCE] Failed to post announcement: {ex.Message}");
                }
            }
            _announcementTimers.Remove(key);
        });
    }

    static TimeSpan GetDelayUntilNextOccurrence(string militaryTime)
    {
        // militaryTime = "HH:MM"
        var parts = militaryTime.Split(':');
        int hour = int.Parse(parts[0]);
        int minute = int.Parse(parts[1]);

        var now = DateTime.Now;
        var next = new DateTime(now.Year, now.Month, now.Day, hour, minute, 0);
        if (next <= now) next = next.AddDays(1);

        return next - now;
    }

    // ── Schedule Announcement handler ─────────────────────────────────────────

    async Task HandleScheduleAnnouncement(SocketSlashCommand command)
    {
        string text = command.Data.Options.FirstOrDefault(o => o.Name == "text")?.Value as string ?? "";
        string time = command.Data.Options.FirstOrDefault(o => o.Name == "time")?.Value as string ?? "";

        // Validate time format
        if (!System.Text.RegularExpressions.Regex.IsMatch(time, @"^\d{2}:\d{2}$") ||
            !int.TryParse(time.Split(':')[0], out int h) || h > 23 ||
            !int.TryParse(time.Split(':')[1], out int m) || m > 59)
        {
            await command.RespondAsync("❌ Invalid time format. Use military time HH:MM (e.g. `14:30`).", ephemeral: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            await command.RespondAsync("❌ Announcement text cannot be empty.", ephemeral: true);
            return;
        }

        // Save to file
        var list = ReadAnnouncementsFile();
        list.Add(new ScheduledAnnouncement(time, text));
        WriteAnnouncementsFile(list);

        // Start the timer
        StartAnnouncementTimer(time, text);

        TimeSpan delay = GetDelayUntilNextOccurrence(time);
        await command.RespondAsync(
            $"✅ Announcement scheduled daily at **{time}**.\n" +
            $"Next post in **{(int)delay.TotalHours}h {delay.Minutes}m**.\n" +
            $"Message: *{text}*");
    }

    // ── Purge Announcement handler ────────────────────────────────────────────

    async Task HandlePurgeAnnouncement(SocketSlashCommand command)
    {
        string time = command.Data.Options.FirstOrDefault(o => o.Name == "time")?.Value as string ?? "";

        if (!System.Text.RegularExpressions.Regex.IsMatch(time, @"^\d{2}:\d{2}$"))
        {
            await command.RespondAsync("❌ Invalid time format. Use military time HH:MM (e.g. `14:30`).", ephemeral: true);
            return;
        }

        // Cancel any running timers for this time
        var keysToCancel = _announcementTimers.Keys.Where(k => k.StartsWith($"{time}|")).ToList();
        foreach (var key in keysToCancel)
        {
            _announcementTimers[key].Cancel();
            _announcementTimers.Remove(key);
        }

        // Remove from saved file
        var list = ReadAnnouncementsFile();
        int countBefore = list.Count;
        list.RemoveAll(a => a.Time == time);
        int removed = countBefore - list.Count;
        WriteAnnouncementsFile(list);

        if (removed == 0)
            await command.RespondAsync($"⚠️ No announcements were scheduled at **{time}**.");
        else
            await command.RespondAsync($"🗑️ Purged **{removed}** announcement(s) scheduled at **{time}**.");
    }

    async Task OnUserJoined(SocketGuildUser user)
    {
        const ulong SANE_ROLE_ID = 1498513330611159081;
        var saneRole = user.Guild.GetRole(SANE_ROLE_ID);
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
            case "learn":
                string factsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WhaleFacts.txt");
                string[] facts = File.ReadAllLines(factsPath);
                Random rng = new Random();
                int count = rng.Next(2, 6);
                var selectedFacts = facts.OrderBy(x => rng.Next()).Take(count)
                    .Select(f => System.Text.RegularExpressions.Regex.Replace(f, @"^\d+\.\s*", "")).ToList();
                await command.RespondAsync("🐳 " + string.Join(" ", selectedFacts));
                break;
            case "learn_what_we_do_for_the_whales": await command.RespondAsync("Under Construction Check Back Later"); break;
            case "donate": await HandleDonate(command); break;
            case "dodge_the_trash": await HandleDodgeTheTrash(command); break;
            case "pardon": await HandlePardon(command); break;
            case "dress_up_whales": await HandleDressUpWhales(command); break;
            case "jail": await HandleJail(command); break;
            case "scheduleannouncement": await HandleScheduleAnnouncement(command); break;
            case "purgeannouncement": await HandlePurgeAnnouncement(command); break;
            case "terminate":
                if (command.User.Id == 652624729865191475UL)
                {
                    await command.RespondAsync("Terminating.");
                    await _client.LogoutAsync();
                    Environment.Exit(0);
                }
                else { await command.RespondAsync("no"); }
                break;
        }
    }

    // ── All remaining methods unchanged ───────────────────────────────────────

    async Task HandleDonate(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunDonate(command));
    }

    async Task HandleDressUpWhales(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunDressUpWhales(command));
    }

    async Task HandleJail(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunTimeout(command));
    }

    static byte[] TintImage(string path, SKColor tint)
    {
        using var original = SKBitmap.Decode(path);
        using var tinted = new SKBitmap(original.Width, original.Height);
        using var canvas = new SKCanvas(tinted);
        canvas.DrawBitmap(original, 0, 0);
        using var paint = new SKPaint { Color = tint.WithAlpha(160), BlendMode = SKBlendMode.SrcATop };
        canvas.DrawRect(0, 0, original.Width, original.Height, paint);
        canvas.Flush();
        using var image = SKImage.FromBitmap(tinted);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static byte[] CompositeImages(params byte[][] layers)
    {
        var bitmaps = layers.Select(SKBitmap.Decode).ToArray();
        int w = bitmaps[0].Width, h = bitmaps[0].Height;
        using var composite = new SKBitmap(w, h);
        using var canvas = new SKCanvas(composite);
        canvas.Clear(SKColors.Transparent);
        foreach (var bmp in bitmaps) { canvas.DrawBitmap(bmp, 0, 0); bmp.Dispose(); }
        canvas.Flush();
        using var image = SKImage.FromBitmap(composite);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    async Task RunTimeout(SocketSlashCommand command)
    {
        const ulong SANE_ROLE_ID = 1498513330611159081;
        var allowedUsers = new HashSet<ulong> { 575371272712880173UL, 652624729865191475UL };
        if (!allowedUsers.Contains(command.User.Id)) { await command.FollowupAsync("no"); return; }

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        if (guild == null) return;

        var targetUser = command.Data.Options.FirstOrDefault(o => o.Name == "user")?.Value as SocketGuildUser;
        var minutes = (long)(command.Data.Options.FirstOrDefault(o => o.Name == "minutes")?.Value ?? 1L);

        if (targetUser == null) { await command.FollowupAsync("Could not find that user.", ephemeral: true); return; }

        var logChannel = guild.GetTextChannel(1493362718986469457);
        if (logChannel != null) await logChannel.SendMessageAsync($"{targetUser.Mention} has been jailed");

        var saneRole = guild.GetRole(SANE_ROLE_ID);
        if (saneRole != null) try { await targetUser.RemoveRoleAsync(saneRole); } catch { }

        var category = guild.CategoryChannels.FirstOrDefault(c => c.Name.Equals("Timeouts", StringComparison.OrdinalIgnoreCase));
        ulong categoryId = category?.Id ?? (await guild.CreateCategoryChannelAsync("Timeouts")).Id;

        string safeName = "timeout-" + targetUser.Username.ToLower().Replace(" ", "-").Replace("#", "").Replace("@", "");
        var timeoutChannel = await guild.CreateTextChannelAsync(safeName, props =>
        {
            props.CategoryId = categoryId;
            props.PermissionOverwrites = new List<Overwrite>
            {
                new Overwrite(guild.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(viewChannel: PermValue.Deny)),
                new Overwrite(targetUser.Id, PermissionTarget.User, new OverwritePermissions(viewChannel: PermValue.Allow, readMessageHistory: PermValue.Allow, sendMessages: PermValue.Deny)),
                new Overwrite(_client.CurrentUser.Id, PermissionTarget.User, new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow))
            };
        });

        await timeoutChannel.SendMessageAsync($"{targetUser.Mention} has been sent to jail");
        await command.FollowupAsync($"⏳ {targetUser.Mention} has been timed out for **{minutes}** minute(s) in {timeoutChannel.Mention}.");

        var cts = new CancellationTokenSource();
        _activeTimeouts[targetUser.Id] = cts;
        try { await Task.Delay(TimeSpan.FromMinutes(minutes), cts.Token); }
        catch (TaskCanceledException) { }
        finally { _activeTimeouts.Remove(targetUser.Id); }

        if (saneRole != null) try { await targetUser.AddRoleAsync(saneRole); } catch { }
        try { await timeoutChannel.DeleteAsync(); } catch { }
        var updatedCategory = guild.CategoryChannels.FirstOrDefault(c => c.Id == categoryId);
        if (updatedCategory != null && !updatedCategory.Channels.Any())
            try { await updatedCategory.DeleteAsync(); } catch { }
    }

    async Task HandlePardon(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunPardon(command));
    }

    async Task RunPardon(SocketSlashCommand command)
    {
        const ulong SANE_ROLE_ID = 1498513330611159081UL;
        var allowedUsers = new HashSet<ulong> { 575371272712880173UL, 652624729865191475UL };
        if (!allowedUsers.Contains(command.User.Id)) { await command.FollowupAsync("no"); return; }

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        if (guild == null) return;

        var targetUser = command.Data.Options.FirstOrDefault(o => o.Name == "user")?.Value as SocketGuildUser;
        if (targetUser == null) { await command.FollowupAsync("Could not find that user.", ephemeral: true); return; }

        if (_activeTimeouts.TryGetValue(targetUser.Id, out var cts)) { cts.Cancel(); _activeTimeouts.Remove(targetUser.Id); }

        string safeName = "timeout-" + targetUser.Username.ToLower().Replace(" ", "-").Replace("#", "").Replace("@", "");
        var timeoutChannels = guild.TextChannels.Where(c => c.Name == safeName).ToList();
        foreach (var ch in timeoutChannels) try { await ch.DeleteAsync(); } catch { }

        var category = guild.CategoryChannels.FirstOrDefault(c => c.Name.Equals("Timeouts", StringComparison.OrdinalIgnoreCase));
        if (category != null && !category.Channels.Any()) try { await category.DeleteAsync(); } catch { }

        var saneRole = guild.GetRole(SANE_ROLE_ID);
        if (saneRole != null) try { await targetUser.AddRoleAsync(saneRole); } catch { }

        await command.FollowupAsync($"{targetUser.Mention} has been pardoned.");
    }

    async Task RunDonate(SocketSlashCommand command)
    {
        var channel = command.Channel as ITextChannel;
        if (channel == null) return;
        var userId = command.User.Id;
        string txtPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WhaleDonations.txt");

        await channel.SendMessageAsync("🐳 How much would you like to donate?");
        var tcs = new TaskCompletionSource<string>();
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        cts.Token.Register(() => tcs.TrySetCanceled());

        Task Handler(SocketMessage msg)
        {
            if (msg.Channel.Id == channel.Id && msg.Author.Id == userId) { tcs.TrySetResult(msg.Content); _ = msg.DeleteAsync(); }
            return Task.CompletedTask;
        }

        _client.MessageReceived += Handler;
        string userInput;
        try { userInput = await tcs.Task; } catch { userInput = "0"; } finally { _client.MessageReceived -= Handler; }

        bool hasIntegers = userInput.Any(char.IsDigit);
        if (hasIntegers)
        {
            string cleaned = new string(userInput.Where(c => char.IsDigit(c) || c == '-').ToArray());
            if (!long.TryParse(cleaned, out long donation)) donation = 0;
            long total = 0;
            if (File.Exists(txtPath)) { string stored = (await File.ReadAllTextAsync(txtPath)).Trim(); long.TryParse(stored, out total); }
            total += donation;
            await File.WriteAllTextAsync(txtPath, total.ToString());
            await channel.SendMessageAsync($"-{userInput}");
            await channel.SendMessageAsync("You donated...");
            await Task.Delay(1000);
            await channel.SendMessageAsync($"[ {donation} ]");
            await Task.Delay(1000);
            await channel.SendMessageAsync($"...dollars to the Whale Foundation! A total of ${total} has been donated thus far. Thank you!");
        }
        else
        {
            var glitchMap = new Dictionary<char, char>
            {
                {'A','6'},{'a','6'},{'B','8'},{'b','8'},{'T','7'},{'t','7'},{'E','3'},{'e','3'},
                {'O','0'},{'o','0'},{'I','1'},{'i','1'},{'S','5'},{'s','5'},{'G','9'},{'g','9'},
                {'L','1'},{'l','1'},{'Z','2'},{'z','2'},
            };
            string glitched = new string(userInput.Select(c => glitchMap.TryGetValue(c, out char r) ? r : c).ToArray()) + "3RR0R";
            long total = 0;
            if (File.Exists(txtPath)) { string stored = (await File.ReadAllTextAsync(txtPath)).Trim(); long.TryParse(stored, out total); }
            await channel.SendMessageAsync($"-{userInput}");
            await channel.SendMessageAsync("You donated...");
            await Task.Delay(1000);
            await channel.SendMessageAsync($"[ {glitched} ]");
            await Task.Delay(1000);
            await channel.SendMessageAsync($"...dollars to the Whale Foundation! A total of ${total} has been donated thus far. Thank you!");
        }
    }

    static async Task<IUserMessage> SendWhaleImage(ITextChannel channel, byte[] png, string caption = "")
    {
        using var stream = new MemoryStream(png);
        return await channel.SendFileAsync(stream, "whale.png", caption);
    }

    async Task<string> WaitForChoice(ITextChannel channel, ulong userId, string[] validChoices, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<string>();
        var cts = new CancellationTokenSource(timeout);
        cts.Token.Register(() => tcs.TrySetCanceled());

        Task Handler(SocketMessage msg)
        {
            if (msg.Channel.Id != channel.Id || msg.Author.Id != userId) return Task.CompletedTask;
            string lower = msg.Content.Trim().ToLower();
            if (validChoices.Contains(lower)) { tcs.TrySetResult(lower); _ = msg.DeleteAsync(); }
            return Task.CompletedTask;
        }

        _client.MessageReceived += Handler;
        try { return await tcs.Task; } catch { return validChoices[0]; } finally { _client.MessageReceived -= Handler; }
    }

    async Task RunDressUpWhales(SocketSlashCommand command)
    {
        var channel = command.Channel as ITextChannel;
        if (channel == null) return;
        var userId = command.User.Id;
        string[] choices = { "pink", "yellow", "blue" };

        int whaleNum = new Random().Next(1, 4);
        string whalePath = Path.Combine(WHALE_ASSETS, $"whale{whaleNum}.png");
        byte[] currentComposite = await File.ReadAllBytesAsync(whalePath);
        IUserMessage? whaleMsg = await SendWhaleImage(channel, currentComposite);

        await channel.SendMessageAsync("🎩 What color Hat? **Pink**, **Yellow**, or **Blue**?");
        string hatChoice = await WaitForChoice(channel, userId, choices, TimeSpan.FromSeconds(30));
        await channel.SendMessageAsync($"-{hatChoice}");
        byte[] hatTinted = TintImage(Path.Combine(WHALE_ASSETS, $"whale{whaleNum}hat.png"), ColorMap[hatChoice]);
        currentComposite = CompositeImages(currentComposite, hatTinted);
        try { await whaleMsg.DeleteAsync(); } catch { }
        whaleMsg = await SendWhaleImage(channel, currentComposite);

        await channel.SendMessageAsync("🐟 What color Tail Cover? **Pink**, **Yellow**, or **Blue**?");
        string tailChoice = await WaitForChoice(channel, userId, choices, TimeSpan.FromSeconds(30));
        await channel.SendMessageAsync($"-{tailChoice}");
        byte[] tailTinted = TintImage(Path.Combine(WHALE_ASSETS, $"whale{whaleNum}tailcover.png"), ColorMap[tailChoice]);
        currentComposite = CompositeImages(currentComposite, tailTinted);
        try { await whaleMsg.DeleteAsync(); } catch { }
        whaleMsg = await SendWhaleImage(channel, currentComposite);

        await channel.SendMessageAsync("🏄 What color Fin Cover? **Pink**, **Yellow**, or **Blue**?");
        string finChoice = await WaitForChoice(channel, userId, choices, TimeSpan.FromSeconds(30));
        await channel.SendMessageAsync($"-{finChoice}");
        byte[] finTinted = TintImage(Path.Combine(WHALE_ASSETS, $"whale{whaleNum}fincover.png"), ColorMap[finChoice]);
        currentComposite = CompositeImages(currentComposite, finTinted);
        try { await whaleMsg.DeleteAsync(); } catch { }
        await SendWhaleImage(channel, currentComposite);

        await Task.Delay(2000);
        await channel.SendMessageAsync("Your whale looks...");
        await Task.Delay(1000);
        await channel.SendMessageAsync("BYUUU...");
        await Task.Delay(1000);
        await channel.SendMessageAsync("TIH...");
        await Task.Delay(1000);
        await channel.SendMessageAsync("FULL!!!");
    }

    async Task HandleWhaleCon(SocketSlashCommand command)
    {
        string title =
            ":whale2: " +
            ":regional_indicator_w::regional_indicator_h::regional_indicator_a::regional_indicator_l::regional_indicator_e: " +
            ":regional_indicator_c::regional_indicator_o::regional_indicator_n: " +
            ":whale2:";
        string message = title + "\n\n🐳  Use the commands below to explore:\n> `/games`\n> `/learn`\n> `/learn_what_we_do_for_the_whales`\n> `/donate`\n\n";
        await command.RespondAsync(message);
    }

    async Task HandleGames(SocketSlashCommand command)
    {
        string border = "🐳--------------------------------🐳";
        string message = border + "\n🐳  **W H A L E  C O N  G A M E S**  🐳\n" + border + "\n\n" +
                         "Choose:\n\n>`/dodge_the_trash`\n>`/dress_up_whales`\n\n" + border;
        await command.RespondAsync(message);
    }

    async Task HandleDodgeTheTrash(SocketSlashCommand command)
    {
        await command.RespondAsync("🐳 Starting...", ephemeral: false);
        _ = Task.Run(() => RunDodgeTheTrash(command));
    }

    async Task RunDodgeTheTrash(SocketSlashCommand command)
    {
        const string BUBBLE = "🫧", WHALE = "🐳", TRASH = "🛍️";
        int whalePos = 1, trashPos = 1, trashRow = 0;
        var channel = command.Channel as ITextChannel;
        if (channel == null) return;

        string BuildGrid(int wPos, int tPos, int tRow)
        {
            string[][] grid = new[] { new[] { BUBBLE, BUBBLE, BUBBLE }, new[] { BUBBLE, BUBBLE, BUBBLE }, new[] { BUBBLE, BUBBLE, BUBBLE } };
            grid[2][wPos] = WHALE;
            grid[tRow][tPos] = TRASH;
            return grid[0][0] + grid[0][1] + grid[0][2] + "\n" + grid[1][0] + grid[1][1] + grid[1][2] + "\n" + grid[2][0] + grid[2][1] + grid[2][2];
        }

        var gameMessage = await channel.SendMessageAsync("Trash is falling on your head!\n" + BuildGrid(whalePos, trashPos, trashRow));
        bool dead = false;

        while (!dead)
        {
            string? move = null;
            IMessage? playerMessage = null;
            var cts = new System.Threading.CancellationTokenSource();
            cts.CancelAfter(TimeSpan.FromSeconds(1));
            TaskCompletionSource<(string move, IMessage msg)> moveTcs = new();

            Task MessageReceived(SocketMessage socketMsg)
            {
                if (socketMsg.Channel.Id != channel.Id) return Task.CompletedTask;
                string content = socketMsg.Content.ToLower();
                if (content.Contains("move left")) moveTcs.TrySetResult(("left", socketMsg));
                else if (content.Contains("move right")) moveTcs.TrySetResult(("right", socketMsg));
                return Task.CompletedTask;
            }

            _client.MessageReceived += MessageReceived;
            try { var r = await moveTcs.Task.WaitAsync(cts.Token); move = r.move; playerMessage = r.msg; }
            catch (OperationCanceledException) { }
            finally { _client.MessageReceived -= MessageReceived; }

            if (move != null)
            {
                try { await playerMessage!.DeleteAsync(); } catch { }
                if (move == "left" && whalePos > 0) whalePos--;
                else if (move == "right" && whalePos < 2) whalePos++;
                if (trashPos != whalePos) { trashRow = 0; trashPos = whalePos; }
            }
            else { trashRow++; }

            if (trashRow == 2 && trashPos == whalePos) { dead = true; try { await gameMessage.DeleteAsync(); } catch { } await channel.SendMessageAsync("💀"); break; }
            if (trashRow == 2 && trashPos != whalePos) { trashRow = 0; trashPos = whalePos; }

            try { await gameMessage.DeleteAsync(); } catch { }
            gameMessage = await channel.SendMessageAsync("Trash is falling on your head!\n" + BuildGrid(whalePos, trashPos, trashRow));
        }
    }
}