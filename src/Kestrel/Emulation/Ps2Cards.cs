using Kestrel.Models;

namespace Kestrel.Emulation;

/// Each PS2 game its own memory card on PCSX2, as on the iPhone (GameMemoryCards): a game can't fill up or spoil the
/// card another game saves to. PCSX2's per-game cards (pcsx2_shared_memory_cards off) are the first slot, named after
/// the file the game starts from, in the save folder the core is given; that is the game's own folder,
/// Saves\pcsx2_libretro\<game id> (CoreCatalog.SaveFolderCores), which Save History, exports and backups already know.
///
/// The shared cards (System\pcsx2\memcards\Mcd001.ps2 and Mcd002.ps2) stay where they are, and Play! keeps using its
/// own. The first time a game starts with its own card, it gets a copy of the shared first card, so the saves it
/// already had are still there (the iPhone copies the shared cards the same way).
public static class Ps2Cards
{
    public const string Core = "pcsx2_libretro";
    /// The core option that gives each game its own card.
    public const string Option = "pcsx2_shared_memory_cards";

    public static string Folder(Game game) => Path.Combine(AppPaths.Saves, Core, game.Id.ToString().ToUpperInvariant());

    private static string SharedCard => Path.Combine(AppPaths.Root, "System", "pcsx2", "memcards", "Mcd001.ps2");

    /// Before the game starts from `content` (its disc, or its playlist): its card under the name PCSX2 will look for.
    /// A card the game had under another name (the game's file was renamed, or the card came from another device) is
    /// renamed to it; a game without one starts from a copy of the shared card.
    public static void Prepare(Game game, string content)
    {
        try
        {
            var folder = AppPaths.Ensure(Folder(game));
            var card = Path.Combine(folder, Path.GetFileNameWithoutExtension(content) + ".ps2");
            if (File.Exists(card)) return;
            var earlier = new DirectoryInfo(folder).EnumerateFiles("*.ps2").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (earlier != null)
            {
                File.Move(earlier.FullName, card);
                Log.Write($"PS2 card: {earlier.Name} is now {Path.GetFileName(card)}");
            }
            else if (File.Exists(SharedCard))
            {
                File.Copy(SharedCard, card);
                Log.Write("PS2 card: the game's own card starts as a copy of the shared card");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write("PS2 card: " + error.Message);
        }
    }
}
