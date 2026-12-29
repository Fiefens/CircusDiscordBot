// Server IDs, permissions, and file locations, all in one place.
static class BotConfig
{
    public const ulong AnnouncementChannelId = 1493362718986469457UL;
    public const ulong MemberRoleId = 1498513330611159081UL;
    public const ulong OwnerId = 652624729865191475UL;

    public static readonly ulong[] GuildIds = { 873004830652788776, 1492987864902930472 };

    // the only people who can use /jail and /pardon
    public static readonly HashSet<ulong> ModeratorIds = new() { 575371272712880173UL, OwnerId };

    public static readonly string TokenPath = InDocuments("token.txt");
    public static readonly string AnnouncementsPath = InDocuments("ScheduledAnnouncements.json");
    public static readonly string WhaleFactsPath = InDocuments("WhaleFacts.txt");
    public static readonly string WhaleDonationsPath = InDocuments("WhaleDonations.txt");

    // exists once every current member has been given the member role
    public static readonly string RolesAssignedPath = InDocuments("SHOBEISCOOL.txt");

    public static readonly string WhaleAssetsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "whale con dress");

    public static readonly string ModelPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "llama-3.2-3b-instruct-q4_k_m.gguf");

    static string InDocuments(string fileName) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), fileName);
}
