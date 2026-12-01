using System.Runtime.CompilerServices;
using NPC2.Core.Services;
using ReactiveUI.Builder;

namespace NPC2.Core.Tests;

internal static class TestModuleInitializer
{
    [ModuleInitializer]
    internal static void Init()
    {
        FormKeyTypeConverter.Register();
        SkyrimIniTestSupport.UseFakeDocuments();
        RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();
    }
}
