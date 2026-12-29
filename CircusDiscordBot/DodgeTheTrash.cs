using Discord;
using Discord.WebSocket;

// /dodge_the_trash: a small emoji game played in chat.
partial class Program
{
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
