using LibHac.Common;
using LibHac.Fs;
using LibHac.Fs.Fsa;
using LibHac.Tools.Fs;
using LibHac.Tools.FsSystem;
using LibHac.Tools.FsSystem.NcaUtils;
using Ryujinx.Common.Configuration;
using Ryujinx.Common.Utilities;
using Ryujinx.HLE.Loaders.Processes.Extensions;
using Ryujinx.Horizon.Sdk.Fssrv.Impl;
using Ryujinx.Horizon.Sdk.Ncm.Impl;
using System;
using System.Collections.Generic;
using System.Linq;
using ApplicationControlProperty = LibHac.Ns.ApplicationControlProperty;
using ContentMetaType = LibHac.Ncm.ContentMetaType;
using ContentType = LibHac.Ncm.ContentType;
using Directory = System.IO.Directory;
using File = System.IO.File;
using Path = System.IO.Path;

namespace Kestrel.RyujinxHost
{
    /// Kestrel Lab's Switch games' updates and DLC (the files the player added with each game).
    public sealed partial class KestrelSwitch
    {
        private static readonly TitleUpdateMetadataJsonSerializerContext _updateJson = new(JsonHelper.GetDefaultSerializerOptions());
        private static readonly DownloadableContentJsonSerializerContext _dlcJson = new(JsonHelper.GetDefaultSerializerOptions());

        /// <summary>
        /// Hands a game's update and DLC to Ryujinx's loader the way its own app's managers do (games\&lt;id&gt;\updates.json
        /// and dlc.json): each file is opened with the keys and kept only if it is this game's. The newest update is
        /// selected. DLC the player had turned off stays off. Returns what was found, for the log ("update 1.2.0, 3 DLC").
        /// </summary>
        public static string PrepareAddOns(string gamePath, string[] files)
        {
            _fileSystem.ReloadKeySet();
            ulong baseId;
            using (IFileSystem game = PartitionFileSystemUtils.OpenApplicationFileSystem(gamePath, _fileSystem))
            {
                Dictionary<ulong, ContentMetaData> programs = game.GetContentData(ContentMetaType.Application, _fileSystem, IntegrityCheckLevel.None);
                if (programs.Count == 0) return "not a game with updates";
                baseId = programs.Keys.First() & ~0x1FFFUL;
            }

            List<(string path, uint version, string display)> updates = new();
            Dictionary<string, List<DownloadableContentNca>> dlc = new(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files ?? Array.Empty<string>())
            {
                if (!File.Exists(file)) continue;
                try
                {
                    using IFileSystem pfs = PartitionFileSystemUtils.OpenApplicationFileSystem(file, _fileSystem);
                    foreach ((ulong id, ContentMetaData content) in pfs.GetContentData(ContentMetaType.Patch, _fileSystem, IntegrityCheckLevel.None))
                    {
                        if ((id & ~0x1FFFUL) != baseId) continue;
                        updates.Add((file, content.Version.Version, DisplayVersion(content)));
                    }
                    foreach (DirectoryEntryEx entry in pfs.EnumerateEntries("/", "*.nca"))
                    {
                        using UniqueRef<IFile> ncaFile = new();
                        if (pfs.OpenFile(ref ncaFile.Ref, entry.FullPath.ToU8Span(), OpenMode.Read).IsFailure()) continue;
                        Nca nca;
                        try { nca = new Nca(_fileSystem.KeySet, ncaFile.Get.AsStorage()); }
                        catch (Exception) { continue; }
                        if (nca.Header.ContentType != NcaContentType.PublicData || (nca.Header.TitleId & ~0x1FFFUL) != baseId) continue;
                        if (!dlc.TryGetValue(file, out List<DownloadableContentNca> list)) dlc[file] = list = new();
                        list.Add(new DownloadableContentNca { FullPath = entry.FullPath, TitleId = nca.Header.TitleId, Enabled = true });
                    }
                }
                catch (Exception error) { _log($"Switch add-on {Path.GetFileName(file)}: {error.Message}"); }
            }

            string folder = Path.Combine(AppDataManager.GamesDirPath, baseId.ToString("x16"));
            Directory.CreateDirectory(folder);
            string summary = "";
            string updatesFile = Path.Combine(folder, "updates.json");
            if (updates.Count > 0)
            {
                var newest = updates.OrderByDescending(u => u.version).First();
                JsonHelper.SerializeToFile(updatesFile, new TitleUpdateMetadata
                {
                    Selected = newest.path,
                    Paths = updates.Select(u => u.path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                }, _updateJson.TitleUpdateMetadata);
                summary = "update " + (newest.display.Length > 0 ? newest.display : "v" + newest.version);
            }
            else if (File.Exists(updatesFile))
            {
                // The update file is gone (moved or deleted): the game starts without it rather than failing.
                TitleUpdateMetadata old = JsonHelper.DeserializeFromFile(updatesFile, _updateJson.TitleUpdateMetadata);
                if (!File.Exists(old.Selected)) File.Delete(updatesFile);
            }

            string dlcFile = Path.Combine(folder, "dlc.json");
            List<DownloadableContentContainer> before = File.Exists(dlcFile) ? JsonHelper.DeserializeFromFile(dlcFile, _dlcJson.ListDownloadableContentContainer) ?? new() : new();
            HashSet<(string, string)> off = before.SelectMany(c => (c.DownloadableContentNcaList ?? new()).Where(n => !n.Enabled).Select(n => (c.ContainerPath?.ToLowerInvariant(), n.FullPath))).ToHashSet();
            List<DownloadableContentContainer> after = new();
            foreach ((string container, List<DownloadableContentNca> ncas) in dlc)
            {
                after.Add(new DownloadableContentContainer
                {
                    ContainerPath = container,
                    DownloadableContentNcaList = ncas.Select(n => { n.Enabled = !off.Contains((container.ToLowerInvariant(), n.FullPath)); return n; }).ToList(),
                });
            }
            // DLC the player added in another way (still on disk) stays listed.
            after.AddRange(before.Where(c => c.ContainerPath != null && File.Exists(c.ContainerPath) && !dlc.ContainsKey(c.ContainerPath)));
            if (after.Count > 0 || File.Exists(dlcFile)) JsonHelper.SerializeToFile(dlcFile, after, _dlcJson.ListDownloadableContentContainer);
            int count = dlc.Values.Sum(l => l.Count);
            if (count > 0) summary += (summary.Length > 0 ? ", " : "") + count + " DLC";
            return summary.Length > 0 ? summary : "no update or DLC";
        }

        private static string DisplayVersion(ContentMetaData content)
        {
            try
            {
                Nca control = content.GetNcaByType(_fileSystem.KeySet, LibHac.Ncm.ContentType.Control);
                if (control == null) return "";
                ApplicationControlProperty nacp = new();
                using UniqueRef<IFile> nacpFile = new();
                control.OpenFileSystem(NcaSectionType.Data, IntegrityCheckLevel.None).OpenFile(ref nacpFile.Ref, "/control.nacp".ToU8Span(), OpenMode.Read).ThrowIfFailure();
                nacpFile.Get.Read(out _, 0, LibHac.Common.SpanHelpers.AsByteSpan(ref nacp), ReadOption.None).ThrowIfFailure();
                return nacp.DisplayVersionString.ToString();
            }
            catch (Exception) { return ""; }
        }
    }
}
