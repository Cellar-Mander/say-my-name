#!/usr/bin/env python3
"""Save a settings file as a release of Say My Name wrote it, for SavedConfigTests.

Builds the release's own SayMyName.Core with a stand-in for the plugin's Configuration, changes most
settings from that release's defaults, and saves them with Dalamud's serializer settings to
SavedConfigs/<version>.json. Needs git, the .NET SDK and nuget.org; not Dalamud or GitHub Packages.

    python3 SayMyName.Core.Tests/SavedConfigs/save_config.py 0.1.2.0              # from tag v0.1.2.0
    python3 SayMyName.Core.Tests/SavedConfigs/save_config.py 0.1.2.0 --ref HEAD   # from the release-prep branch

Then add the version, with what its file should load as, to SavedConfigTests.Expected.
"""

import argparse
import io
import subprocess
import sys
import tarfile
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent

# Only 0.1.0.0's settings offered None as the tab colour, which meant no tab highlighting
TAB_COLOUR_NONE = {"0.1.0.0"}

CSPROJ = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <!-- The files name the plugin's type, SayMyName.Configuration in assembly SayMyName -->
    <AssemblyName>SayMyName</AssemblyName>
    <RootNamespace>SayMyName</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Newtonsoft.Json" Version="13.0.4" />
    <ProjectReference Include="../core/SayMyName.Core.csproj" />
  </ItemGroup>
</Project>
"""

# Compiles against every release's Core: settings a release may lack are set by name, and skipped if absent
PROGRAM = r"""using Newtonsoft.Json;
using SayMyName;
using SayMyName.Core;

var c = new Configuration();
c.Normalize();
void Set(string name, object value) => typeof(Configuration).GetProperty(name)?.SetValue(c, value);
c.Triggers[TriggerKind.Name].Channels.Remove(ChatChannel.Say);
c.Triggers[TriggerKind.You].Channels.Clear();
c.Triggers[TriggerKind.Emote].Enabled = !c.Triggers[TriggerKind.Emote].Enabled;
c.Triggers[TriggerKind.TargetSpeaks].Enabled = !c.Triggers[TriggerKind.TargetSpeaks].Enabled;
Set("NameCaseSensitive", false);
// Releases before per-character lists kept one pair for every character
Set("Nicknames", "Ro\nBig Ro");
Set("CustomWords", "raid\ngood morning");
var listsType = typeof(ConfigurationBase).Assembly.GetType("SayMyName.Core.CharacterLists");
var setListsFor = typeof(ConfigurationBase).GetMethod("SetListsFor");
if (listsType != null && setListsFor != null)
{
    setListsFor.Invoke(c, [0x0040_0000_1234_5678UL, Activator.CreateInstance(listsType, "Ro\nBig Ro", "raid\ngood morning")]);
    setListsFor.Invoke(c, [0x0040_0000_8765_4321UL, Activator.CreateInstance(listsType, "Bobby", "")]);
}
Set("CustomWordsCaseSensitive", true);
Set("TargetSpeaksOnlyTargetingYou", false);
Set("PlaySound", false);
Set("SoundEffect", 7);
Set("SoundVolume", 40);
Set("CooldownSeconds", 12);
Set("Highlight", false);
Set("HighlightTextColor", (ushort)45);
Set("HighlightGlowColor", (ushort)0);
Set("TabHighlightColor", (ushort)(args[0] == "none" ? 0 : 31));
Set("ExpandedSections", new HashSet<SettingsSection> { SettingsSection.Sound, SettingsSection.Highlight });

// Dalamud's PluginConfigurations saves plugin configs with these settings
var settings = new JsonSerializerSettings
{
    TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
    TypeNameHandling = TypeNameHandling.Objects,
};
Console.Write(JsonConvert.SerializeObject(c, Formatting.Indented, settings));

namespace SayMyName
{
    // The plugin's Configuration, without Dalamud's interface; IPluginConfiguration adds only Version
    public class Configuration : ConfigurationBase
    {
        public int Version { get; set; } = 0;
    }
}
"""


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("version", help="the release's version, e.g. 0.1.2.0; names the file")
    parser.add_argument("--ref", help="the commit to build its Core from (default: tag v<version>)")
    args = parser.parse_args()
    ref = args.ref or f"v{args.version}"

    repo = Path(subprocess.check_output(["git", "rev-parse", "--show-toplevel"], cwd=HERE, text=True).strip())
    archive = subprocess.check_output(["git", "archive", ref, "SayMyName.Core"], cwd=repo)

    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        core = work / "core"
        with tarfile.open(fileobj=io.BytesIO(archive)) as tar:
            tar.extractall(work, filter="data")
        (work / "SayMyName.Core").rename(core)
        # Locked to the repo's restore graph, which this project doesn't share
        (core / "packages.lock.json").unlink(missing_ok=True)
        app = work / "app"
        app.mkdir()
        (app / "SayMyName.csproj").write_text(CSPROJ, encoding="utf-8")
        (app / "Program.cs").write_text(PROGRAM, encoding="utf-8")

        tab = "none" if args.version in TAB_COLOUR_NONE else "colour"
        # IsPlogonBuild skips the Buildingway.Build SDK, which needs GitHub Packages
        run = subprocess.run(
            ["dotnet", "run", "--project", str(app), "--property:IsPlogonBuild=True", "-v", "q", "--", tab],
            cwd=work, capture_output=True, text=True, check=False)
        if run.returncode != 0:
            sys.stderr.write(run.stdout + run.stderr)
            return run.returncode

    out = HERE / f"{args.version}.json"
    out.write_text(run.stdout + "\n", encoding="utf-8", newline="\n")
    print(f"Wrote {out.relative_to(repo)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
