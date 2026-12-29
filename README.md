# Circus Discord Bot

A Discord bot in C# that keeps a server organized and a little weird. It moderates, posts daily announcements, runs whale-themed minigames, and uses a language model on your own computer to keep the questions channel on topic.

**Built with:** C#, .NET 8, Discord.Net, LLamaSharp (Llama 3.2 3B), SkiaSharp

## Is that really a question?

Checking for a question mark doesn't work. "anyone know a good pizza place" is a question, and "i ate a popsicle today?" isn't. So the bot asks a small language model, which runs locally with no API and no cost per message.

```mermaid
flowchart LR
    A[Message in #questions] --> B[Queue]
    B --> C[Local language model]
    C -->|Yes| D[Message stays]
    C -->|No| E[Message removed]
    E --> F[Author gets a DM]
```

Messages wait in a queue and are checked one at a time, so a busy channel never runs the model twice at once.

## Commands

| Command | What it does |
|---|---|
| `/jail` | Moves someone to a private, read-only channel for a set number of minutes |
| `/pardon` | Lets them out early |
| `/scheduleannouncement` | Posts a message every day at a set time, even after a restart |
| `/purgeannouncement` | Cancels every announcement at that time |
| `/whalecon` | Opens the Whale Con menu |
| `/games` | Lists the games |
| `/dodge_the_trash` | Steer a whale away from falling trash |
| `/dress_up_whales` | Pick colors for a whale's hat, tail, and fins |
| `/learn` | Shares a few whale facts |
| `/donate` | Makes a pretend donation to the whales |
| `/terminate` | Shuts the bot down (owner only) |

## How the code is organized

| File | What's in it |
|---|---|
| `Program.cs` | Startup and slash command routing |
| `BotConfig.cs` | Server IDs, permissions, and file paths |
| `QuestionFilter.cs` | The message queue and language model |
| `Announcements.cs` | Daily announcements |
| `Moderation.cs` | Jail and pardon |
| `WhaleCon.cs` | Menus, facts, and donations |
| `DressUpWhales.cs` | Image tinting and layering |
| `DodgeTheTrash.cs` | The emoji game |

## Running it

You'll need the [.NET 8 SDK](https://dotnet.microsoft.com/download) and a Discord bot with the Server Members and Message Content intents turned on.

1. Save your bot token as `token.txt` in your Documents folder. Never commit it.
2. Put `llama-3.2-3b-instruct-q4_k_m.gguf` in your user folder.
3. Change the IDs in `BotConfig.cs` to match your server.
4. For the whale features, add `WhaleFacts.txt` to Documents and the whale images to a `whale con dress` folder on your desktop.
5. Run it:

```
dotnet run --project CircusDiscordBot
```

## About AI use

I wrote most of the logic, and AI helped with much of the Discord.Net code.
