{
  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";
  inputs.self.submodules = true;

  outputs = { nixpkgs, ... }:
    let
      pkgs = nixpkgs.legacyPackages.x86_64-linux;
      inherit (pkgs) lib;
      dotnetSdk = pkgs.dotnet-sdk_10;
      dotnetRuntime = pkgs.dotnet-runtime_10;
      nativeLibs = with pkgs; [
        fontconfig
        freetype
        libGL
        libice
        libsm
        libx11
        libxcursor
        libxext
        libxfixes
        libxi
        libxinerama
        libxkbcommon
        libxrandr
        libxrender
        libxxf86vm
        wayland
      ];
      libraryPath = lib.makeLibraryPath nativeLibs;
      npc2-gui-dev = pkgs.writeShellScriptBin "npc2-gui-dev" ''
        export LD_LIBRARY_PATH=${libraryPath}''${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}
        exec dotnet run --project src/NPC2.Gui "$@"
      '';
      npc2-cli-dev = pkgs.writeShellScriptBin "npc2-cli-dev" ''
        export LD_LIBRARY_PATH=${libraryPath}''${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}
        exec dotnet run --project src/NPC2.Cli -- "$@"
      '';
      commonFileset = [
        ./src/NPC2.Core
        ./Directory.Build.props
        ./Directory.Packages.props
        ./global.json
        ./.editorconfig
        ./external/Directory.Build.props
        ./external/Directory.Build.targets
        ./external/Directory.Packages.props
        ./external/.editorconfig
        ./external/SkyRender/Directory.Build.props
        ./external/SkyRender/global.json
        ./external/SkyRender/.editorconfig
        ./external/SkyRender/src/SkyRender
        ./external/SkyRender/src/SkyRender.Character
        ./external/SkyRender/src/SkyRender.Character.Core
        ./external/NiflySharp/NiflySharp
        ./external/NiflySharp/NiflySharp.Generator
        ./external/NiflySharp/nifxml
      ];
      mkNpc2 = { pname, projectFile, extraFileset, description, extraArgs ? { } }: pkgs.buildDotnetModule ({
        inherit pname projectFile;
        version = "0-unstable";
        src = lib.fileset.toSource {
          root = ./.;
          fileset = lib.fileset.unions (commonFileset ++ extraFileset);
        };
        nugetDeps = ./nix/deps.json;
        dotnet-sdk = dotnetSdk;
        dotnet-runtime = dotnetRuntime;
        executables = [ pname ];
        runtimeDeps = nativeLibs;
        makeWrapperArgs = [ "--suffix LD_LIBRARY_PATH : /run/opengl-driver/lib:${lib.makeLibraryPath [ pkgs.mesa ]}" ];
        meta = {
          inherit description;
          license = lib.licenses.gpl3Plus;
          platforms = [ "x86_64-linux" ];
          mainProgram = pname;
        };
      } // extraArgs);
      cliFileset = [ ./src/NPC2.Cli ];
      guiFileset = [ ./src/NPC2.Gui ./external/SkyRender/src/SkyRender.Avalonia ];
      npc2-cli = mkNpc2 {
        pname = "npc2-cli";
        projectFile = "src/NPC2.Cli/NPC2.Cli.csproj";
        extraFileset = cliFileset;
        description = "Headless N.P.C.2 CLI";
      };
      npc2 = mkNpc2 {
        pname = "npc2";
        projectFile = "src/NPC2.Gui/NPC2.Gui.csproj";
        extraFileset = guiFileset;
        description = "N.P.C.2 desktop GUI";
        extraArgs = {
          nativeBuildInputs = [ pkgs.copyDesktopItems pkgs.imagemagick ];
          desktopItems = [
            (pkgs.makeDesktopItem {
              name = "npc2";
              exec = "npc2";
              icon = "npc2";
              startupWMClass = "npc2";
              desktopName = "NPC Plugin Chooser 2";
              categories = [ "Game" "Utility" ];
            })
          ];
          postInstall = ''
            ico="src/NPC2.Gui/Resources/NPC Logo.ico"
            frame=$(magick identify -format '%[fx:w*h] %s\n' "$ico" | sort -n | tail -1 | cut -d' ' -f2)
            mkdir -p $out/share/icons/hicolor/256x256/apps
            magick "$ico[$frame]" -resize 256x256 $out/share/icons/hicolor/256x256/apps/npc2.png
          '';
        };
      };
      npc2-lock = mkNpc2 {
        pname = "npc2-lock";
        projectFile = [ "src/NPC2.Gui/NPC2.Gui.csproj" "src/NPC2.Cli/NPC2.Cli.csproj" ];
        extraFileset = cliFileset ++ guiFileset;
        description = "Lock generator for nix/deps.json";
      };
    in {
      packages.x86_64-linux = {
        inherit npc2 npc2-cli;
        update-deps = npc2-lock.fetch-deps;
        default = npc2-cli;
      };
      devShells.x86_64-linux.default = pkgs.mkShell {
        packages = [ dotnetSdk npc2-gui-dev npc2-cli-dev ];
        DOTNET_CLI_TELEMETRY_OPTOUT = "1";
      };
    };
}
