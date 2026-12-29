using System.Text.RegularExpressions;
using Discord;
using Discord.WebSocket;

// The Whale Con menus, whale facts, and pretend donations.
partial class Program
{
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

    async Task HandleLearn(SocketSlashCommand command)
    {
        string factsPath = BotConfig.WhaleFactsPath;
        string[] facts = File.ReadAllLines(factsPath);
        Random rng = new Random();
        int count = rng.Next(2, 6);
        var selectedFacts = facts.OrderBy(x => rng.Next()).Take(count)
            .Select(f => Regex.Replace(f, @"^\d+\.\s*", "")).ToList();
        await command.RespondAsync("🐳 " + string.Join(" ", selectedFacts));
    }

    async Task HandleDonate(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunDonate(command));
    }

    async Task RunDonate(SocketSlashCommand command)
    {
        var channel = command.Channel as ITextChannel;
        if (channel == null) return;
        var userId = command.User.Id;
        string txtPath = BotConfig.WhaleDonationsPath;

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
}
