using Discord;
using Discord.WebSocket;
using SkiaSharp;

// /dress_up_whales: tints and layers images to dress a whale.
partial class Program
{
    private static readonly Dictionary<string, SKColor> ColorMap = new()
    {
        { "pink",   new SKColor(255, 105, 180) },
        { "yellow", new SKColor(255, 215,   0) },
        { "blue",   new SKColor(30,  144, 255) },
    };

    async Task HandleDressUpWhales(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: false);
        _ = Task.Run(() => RunDressUpWhales(command));
    }

    async Task RunDressUpWhales(SocketSlashCommand command)
    {
        var channel = command.Channel as ITextChannel;
        if (channel == null) return;
        var userId = command.User.Id;
        string[] choices = { "pink", "yellow", "blue" };

        int whaleNum = new Random().Next(1, 4);
        string whalePath = Path.Combine(BotConfig.WhaleAssetsPath, $"whale{whaleNum}.png");
        byte[] currentComposite = await File.ReadAllBytesAsync(whalePath);
        IUserMessage? whaleMsg = await SendWhaleImage(channel, currentComposite);

        await channel.SendMessageAsync("🎩 What color Hat? **Pink**, **Yellow**, or **Blue**?");
        string hatChoice = await WaitForChoice(channel, userId, choices, TimeSpan.FromSeconds(30));
        await channel.SendMessageAsync($"-{hatChoice}");
        byte[] hatTinted = TintImage(Path.Combine(BotConfig.WhaleAssetsPath, $"whale{whaleNum}hat.png"), ColorMap[hatChoice]);
        currentComposite = CompositeImages(currentComposite, hatTinted);
        try { await whaleMsg.DeleteAsync(); } catch { }
        whaleMsg = await SendWhaleImage(channel, currentComposite);

        await channel.SendMessageAsync("🐟 What color Tail Cover? **Pink**, **Yellow**, or **Blue**?");
        string tailChoice = await WaitForChoice(channel, userId, choices, TimeSpan.FromSeconds(30));
        await channel.SendMessageAsync($"-{tailChoice}");
        byte[] tailTinted = TintImage(Path.Combine(BotConfig.WhaleAssetsPath, $"whale{whaleNum}tailcover.png"), ColorMap[tailChoice]);
        currentComposite = CompositeImages(currentComposite, tailTinted);
        try { await whaleMsg.DeleteAsync(); } catch { }
        whaleMsg = await SendWhaleImage(channel, currentComposite);

        await channel.SendMessageAsync("🏄 What color Fin Cover? **Pink**, **Yellow**, or **Blue**?");
        string finChoice = await WaitForChoice(channel, userId, choices, TimeSpan.FromSeconds(30));
        await channel.SendMessageAsync($"-{finChoice}");
        byte[] finTinted = TintImage(Path.Combine(BotConfig.WhaleAssetsPath, $"whale{whaleNum}fincover.png"), ColorMap[finChoice]);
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

    static async Task<IUserMessage> SendWhaleImage(ITextChannel channel, byte[] png, string caption = "")
    {
        using var stream = new MemoryStream(png);
        return await channel.SendFileAsync(stream, "whale.png", caption);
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
}
