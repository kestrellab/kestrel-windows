using LibHac.Common;
using LibHac.Fs;
using LibHac.Fs.Fsa;
using LibHac.FsSystem;
using LibHac.Tools.Fs;
using LibHac.Tools.FsSystem;
using LibHac.Tools.FsSystem.NcaUtils;
using Ryujinx.HLE.Loaders.Processes.Extensions;
using Ryujinx.Horizon.Sdk.Fssrv.Impl;
using Ryujinx.Horizon.Sdk.Ncm.Impl;
using Ryujinx.Horizon.Sdk.Ns.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ApplicationControlProperty = LibHac.Ns.ApplicationControlProperty;
using ContentMetaType = LibHac.Ncm.ContentMetaType;
using ContentType = LibHac.Ncm.ContentType;
using Path = System.IO.Path;

namespace Kestrel.RyujinxHost
{
    /// A Switch game's own name, publisher, version and icon, for its cover in the library (after Texel 1.0.6's
    /// switch-game-info, which reads the same control data).
    public sealed partial class KestrelSwitch
    {
        /// <summary>
        /// Reads the game's control data (control.nacp and its icon) from an .nsp, .xci or .nro. Returns
        /// { name, title ID (16 hex digits), publisher, version } and writes the icon (a JPEG) to `iconFile`, or deletes
        /// `iconFile` when the game has none. Returns null when the file can't be read, missing keys included. Doesn't
        /// touch a running game: it opens the file on its own.
        /// </summary>
        public static string[] GameInfo(string gamePath, string iconFile)
        {
            try
            {
                ApplicationControlProperty nacp = new();
                byte[] icon = null;
                string titleId = "";
                string extension = Path.GetExtension(gamePath).ToLowerInvariant();
                if (extension == ".nro")
                {
                    if (!ReadNro(gamePath, ref nacp, out icon)) return null;
                }
                else
                {
                    _fileSystem.ReloadKeySet();
                    using IFileSystem game = PartitionFileSystemUtils.OpenApplicationFileSystem(gamePath, _fileSystem);
                    Dictionary<ulong, ContentMetaData> programs = game.GetContentData(ContentMetaType.Application, _fileSystem, IntegrityCheckLevel.None);
                    if (programs.Count == 0) return null;
                    (ulong id, ContentMetaData content) = programs.OrderBy(p => p.Key).First();
                    titleId = id.ToString("X16");
                    Nca control = content.GetNcaByType(_fileSystem.KeySet, ContentType.Control);
                    if (control == null) return null;
                    IFileSystem controlFs = control.OpenFileSystem(NcaSectionType.Data, IntegrityCheckLevel.None);
                    using (UniqueRef<IFile> nacpFile = new())
                    {
                        controlFs.OpenFile(ref nacpFile.Ref, "/control.nacp".ToU8Span(), OpenMode.Read).ThrowIfFailure();
                        nacpFile.Get.Read(out _, 0, SpanHelpers.AsByteSpan(ref nacp), ReadOption.None).ThrowIfFailure();
                    }
                    icon = ReadIcon(controlFs, NameLanguage(ref nacp));
                }

                int language = NameLanguage(ref nacp);
                if (language < 0) return null;
                string name = nacp.Title[language].NameString.ToString().Trim();
                string publisher = nacp.Title[language].PublisherString.ToString().Trim();
                if (name.Length == 0) return null;

                if (!string.IsNullOrEmpty(iconFile))
                {
                    if (icon is { Length: > 0 })
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(iconFile)));
                        File.WriteAllBytes(iconFile + ".tmp", icon);
                        File.Move(iconFile + ".tmp", iconFile, true);
                    }
                    else if (File.Exists(iconFile)) File.Delete(iconFile);
                }
                return new[] { name, titleId, publisher, nacp.DisplayVersionString.ToString().Trim() };
            }
            catch (Exception error)
            {
                _log($"Switch game info {Path.GetFileName(gamePath)}: {error.GetType().Name}: {error.Message}");
                return null;
            }
        }

        /// American English when the game has a name in it, otherwise the first language that has one; -1 for none.
        private static int NameLanguage(ref ApplicationControlProperty nacp)
        {
            if (!nacp.Title[(int)TitleLanguage.AmericanEnglish].NameString.IsEmpty()) return (int)TitleLanguage.AmericanEnglish;
            for (int i = 0; i < 16; i++)
            {
                if (!nacp.Title[i].NameString.IsEmpty()) return i;
            }
            return -1;
        }

        /// The icon in the name's language (icon_AmericanEnglish.dat and so on), otherwise any icon the game has.
        private static byte[] ReadIcon(IFileSystem controlFs, int language)
        {
            var names = new List<string>();
            if (language >= 0) names.Add($"/icon_{(TitleLanguage)language}.dat");
            foreach (DirectoryEntryEx entry in controlFs.EnumerateEntries("/", "icon_*.dat"))
            {
                if (!names.Contains(entry.FullPath)) names.Add(entry.FullPath);
            }
            foreach (string name in names)
            {
                using UniqueRef<IFile> file = new();
                if (controlFs.OpenFile(ref file.Ref, name.ToU8Span(), OpenMode.Read).IsFailure()) continue;
                using MemoryStream stream = new();
                file.Get.AsStream().CopyTo(stream);
                if (stream.Length > 0) return stream.ToArray();
            }
            return null;
        }

        /// Homebrew (.nro): the control data and icon are in its asset section ("ASET"), when it has one.
        private static bool ReadNro(string path, ref ApplicationControlProperty nacp, out byte[] icon)
        {
            icon = null;
            using FileStream file = File.OpenRead(path);
            using BinaryReader reader = new(file);
            file.Seek(24, SeekOrigin.Begin);
            long assetOffset = reader.ReadUInt32();
            if (assetOffset + 0x38 > file.Length) return false;
            file.Seek(assetOffset, SeekOrigin.Begin);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "ASET") return false;
            file.Seek(assetOffset + 8, SeekOrigin.Begin);
            long iconOffset = reader.ReadInt64(), iconSize = reader.ReadInt64();
            long nacpOffset = reader.ReadInt64(), nacpSize = reader.ReadInt64();
            int size = SpanHelpers.AsByteSpan(ref nacp).Length;
            if (nacpSize < size || assetOffset + nacpOffset + size > file.Length) return false;
            file.Seek(assetOffset + nacpOffset, SeekOrigin.Begin);
            reader.ReadBytes(size).CopyTo(SpanHelpers.AsByteSpan(ref nacp));
            if (iconSize > 0 && iconSize < 1 << 20 && assetOffset + iconOffset + iconSize <= file.Length)
            {
                file.Seek(assetOffset + iconOffset, SeekOrigin.Begin);
                icon = reader.ReadBytes((int)iconSize);
            }
            return true;
        }
    }
}
