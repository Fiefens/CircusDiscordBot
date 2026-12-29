using System.Text.Json;
using System.Text.RegularExpressions;
using Discord;
using Discord.WebSocket;

// Daily announcements. They are saved to a file, so they survive a restart.
partial class Program
{
    private readonly Dictionary<string, CancellationTokenSource> _announcementTimers = new(); // key = "HH:MM|text"

    private record ScheduledAnnouncement(string Time, string Text); // Time = "HH:MM"

    List<ScheduledAnnouncement> ReadAnnouncementsFile()
    {
        if (!File.Exists(BotConfig.AnnouncementsPath)) return new();
        try
        {
            string json = File.ReadAllText(BotConfig.AnnouncementsPath);
            return JsonSerializer.Deserialize<List<ScheduledAnnouncement>>(json) ?? new();
        }
        catch { return new(); }
    }

    void WriteAnnouncementsFile(List<ScheduledAnnouncement> list)
    {
        string json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(BotConfig.AnnouncementsPath, json);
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
                    var channel = _client.GetChannel(BotConfig.AnnouncementChannelId) as ITextChannel;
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

    async Task HandleScheduleAnnouncement(SocketSlashCommand command)
    {
        string text = command.Data.Options.FirstOrDefault(o => o.Name == "text")?.Value as string ?? "";
        string time = command.Data.Options.FirstOrDefault(o => o.Name == "time")?.Value as string ?? "";

        // Validate time format
        if (!Regex.IsMatch(time, @"^\d{2}:\d{2}$") ||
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

    async Task HandlePurgeAnnouncement(SocketSlashCommand command)
    {
        string time = command.Data.Options.FirstOrDefault(o => o.Name == "time")?.Value as string ?? "";

        if (!Regex.IsMatch(time, @"^\d{2}:\d{2}$"))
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
}
