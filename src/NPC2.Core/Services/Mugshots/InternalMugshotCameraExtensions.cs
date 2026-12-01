using NPC2.Core.Models;
using SkyRender;
using SkyRender.Character.Offscreen;

namespace NPC2.Core.Services.Mugshots;

public static class InternalMugshotCameraExtensions
{
    public static CameraFraming.MeshAware AutoFraming(this InternalMugshotSettings cfg)
    {
        var shapes = new List<FramingShape> { new() { Selector = FramingShapeSelector.PrimaryHead.Instance } };
        if (cfg.IncludeAccessories)
        {
            shapes.Add(new FramingShape
            {
                Selector = FramingShapeSelector.HeadAccessories.Instance,
                Filter = FramingShapeFilter.AboveLowerYOfPrimaryHead.Instance,
                Padding = cfg.HairAbovePadding,
            });
        }

        return new CameraFraming.MeshAware(shapes, FrameTopFraction: cfg.HeadTopFraction,
            FrameBottomFraction: cfg.HeadBottomFraction, Yaw: cfg.Yaw, Pitch: cfg.Pitch);
    }

    public static CameraFraming.OrbitState ManualOrbit(this InternalMugshotSettings cfg) =>
        new(cfg.ManualDistance, cfg.ManualAzimuth, cfg.ManualElevation, cfg.ManualTargetX, cfg.ManualTargetY, cfg.ManualTargetZ);

    public static void ApplyManualTo(this InternalMugshotSettings cfg, OrbitCamera camera)
    {
        camera.Distance = cfg.ManualDistance;
        camera.Azimuth = cfg.ManualAzimuth;
        camera.Elevation = cfg.ManualElevation;
        camera.Target = new OpenTK.Mathematics.Vector3(cfg.ManualTargetX, cfg.ManualTargetY, cfg.ManualTargetZ);
    }

    public static void CaptureManualFrom(this InternalMugshotSettings cfg, OrbitCamera camera)
    {
        cfg.ManualDistance = camera.Distance;
        cfg.ManualAzimuth = camera.Azimuth;
        cfg.ManualElevation = camera.Elevation;
        cfg.ManualTargetX = camera.Target.X;
        cfg.ManualTargetY = camera.Target.Y;
        cfg.ManualTargetZ = camera.Target.Z;
    }
}
