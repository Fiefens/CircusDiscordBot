using Discord;
using Discord.WebSocket;

// /jail and /pardon: moves someone into a private read-only channel for a set time.
partial class Program
{
    private readonly Dictionary<ulong, CancellationTokenSource> _activeTimeouts = new();

    async Task HandleJail(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunTimeout(command));
    }

    async Task RunTimeout(SocketSlashCommand command)
    {
        if (!BotConfig.ModeratorIds.Contains(command.User.Id)) { await command.FollowupAsync("no"); return; }

        var guild = (command.Channel as SocketGuildChannel)?.Guild;
        if (guild == null) return;

        var targetUser = command.Data.Options.FirstOrDefault(o => o.Name == "user")?.Value as SocketGuildUser;
        var minutes = (long)(command.Data.Options.FirstOrDefault(o => o.Name == "minutes")?.Value ?? 1L);

        if (targetUser == null) { await command.FollowupAsync("Could not find that user.", ephemeral: true); return; }

        var logChannel = guild.GetTextChannel(BotConfig.AnnouncementChannelId);
        if (logChannel != null) await logChannel.SendMessageAsync($"{targetUser.Mention} has been jailed");

        var saneRole = guild.GetRole(BotConfig.MemberRoleId);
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
        if (!BotConfig.ModeratorIds.Contains(command.User.Id)) { await command.FollowupAsync("no"); return; }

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

        var saneRole = guild.GetRole(BotConfig.MemberRoleId);
        if (saneRole != null) try { await targetUser.AddRoleAsync(saneRole); } catch { }

        await command.FollowupAsync($"{targetUser.Mention} has been pardoned.");
    }
}
