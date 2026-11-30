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
        libxkbcommon
        libxrandr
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
      npc2-cli = pkgs.buildDotnetModule {
        pname = "npc2-cli";
        version = "0-unstable";
        src = lib.fileset.toSource {
          root = ./.;
          fileset = lib.fileset.unions [
            ./src/NPC2.Core
            ./src/NPC2.Cli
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
        };
        projectFile = "src/NPC2.Cli/NPC2.Cli.csproj";
        nugetDeps = ./nix/deps.json;
        dotnet-sdk = dotnetSdk;
        dotnet-runtime = dotnetRuntime;
        executables = [ "npc2-cli" ];
        runtimeDeps = nativeLibs;
        makeWrapperArgs = [ "--suffix LD_LIBRARY_PATH : ${lib.makeLibraryPath [ pkgs.mesa ]}" ];
        meta = {
          description = "Headless N.P.C.2 CLI";
          license = lib.licenses.gpl3Plus;
          platforms = [ "x86_64-linux" ];
          mainProgram = "npc2-cli";
        };
      };
    in {
      packages.x86_64-linux = {
        inherit npc2-cli;
        default = npc2-cli;
      };
      devShells.x86_64-linux.default = pkgs.mkShell {
        packages = [ dotnetSdk npc2-gui-dev npc2-cli-dev ];
        DOTNET_CLI_TELEMETRY_OPTOUT = "1";
      };
    };
}
