using System.Globalization;
using System.Text.RegularExpressions;

namespace Mash.GUI.MNXArchiver.Plugins.Rar;

internal static partial class RarVolumes {
    [GeneratedRegex(@"\A(.+)\.part([0-9]+)\.rar\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberedPart();

    [GeneratedRegex(@"\A(.+)\.([r-z])([0-9]{2})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LetteredPart();

    internal static FileInfo[] Discover(string path, RarCancellation cancellation) {
        string name = Path.GetFileName(path);
        Match numbered = NumberedPart().Match(name);
        Match lettered = LetteredPart().Match(name);
        string directory = Path.GetDirectoryName(path)!;
        if (!numbered.Success && !lettered.Success && !Path.GetExtension(name).Equals(".rar", StringComparison.OrdinalIgnoreCase)) {
            return [new FileInfo(path)];
            }

        string stem = numbered.Success ? numbered.Groups[1].Value
            : lettered.Success ? lettered.Groups[1].Value : Path.GetFileNameWithoutExtension(name);
        SortedDictionary<int, FileInfo> volumes = new SortedDictionary<int, FileInfo>();
        foreach (string file in Directory.EnumerateFiles(directory)) {
            cancellation.Check();
            string candidate = Path.GetFileName(file);
            if (TryGetPart(candidate, stem, numbered.Success, out int index)
                && !volumes.TryAdd(index, new FileInfo(file))) {
                throw new InvalidDataException("The RAR volume sequence contains duplicate part numbers.");
                }
            }
        if (volumes.Count <= 1 && !numbered.Success && !lettered.Success) {
            return [new FileInfo(path)];
            }

        int expected = numbered.Success ? 1 : 0;
        // Both naming schemes must form one uninterrupted sequence from the first volume.
        foreach ((int index, FileInfo volume) in volumes) {
            if (index != expected++) {
                throw new InvalidDataException("A RAR volume is missing before " + volume.Name + ".");
                }
            RarPaths.CheckFile(volume.FullName);
            }
        if (volumes.Count == 0) {
            throw new InvalidDataException("The first RAR volume could not be found.");
            }
        return volumes.Values.ToArray();
        }

    private static bool TryGetPart(string name, string stem, bool numbered, out int index) {
        index = 0;
        if (numbered) {
            Match match = NumberedPart().Match(name);
            return SameStem(match, stem)
                && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out index);
            }
        if (name.Equals(stem + ".rar", StringComparison.OrdinalIgnoreCase)) {
            return true;
            }
        Match part = LetteredPart().Match(name);
        if (!SameStem(part, stem)) {
            return false;
            }
        index = 1 + (char.ToLowerInvariant(part.Groups[2].Value[0]) - 'r') * 100
            + int.Parse(part.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
        }

    private static bool SameStem(Match match, string stem) {
        return match.Success && match.Groups[1].Value.Equals(stem, StringComparison.OrdinalIgnoreCase);
        }
    }
