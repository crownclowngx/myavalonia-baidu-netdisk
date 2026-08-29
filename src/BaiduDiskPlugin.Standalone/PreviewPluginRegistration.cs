using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using MyAvaloniaManagement.PluginSdk;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Standalone;

/// <summary>Standalone 只复用真实模块组合，不模拟 manifest、Dock 或 Host 状态机。</summary>
internal sealed class PreviewPluginRegistration : IPluginRegistration
{
    public PluginId PluginId => Constants.PluginIds.Plugin;
    public IServiceCollection Services { get; } = new ServiceCollection();
    public Type? LifecycleType { get; private set; }

    public void UseLifecycle<TLifecycle>() where TLifecycle : class, IPluginLifecycle
    {
        LifecycleType = typeof(TLifecycle);
        Services.AddSingleton<TLifecycle>();
    }

    public void AddDocument<TDocument, TView>(DocumentDescriptor descriptor)
        where TDocument : class, IPluginDocument
        where TView : Control, new()
    {
        Services.AddScoped<TDocument>();
        Services.AddTransient<TView>();
    }

    public void AddPersistableDocument<TDocument, TView>(DocumentDescriptor descriptor)
        where TDocument : class, IPersistablePluginDocument
        where TView : Control, new()
    {
        Services.AddScoped<TDocument>();
        Services.AddTransient<TView>();
    }

    public void AddTool<TTool, TView>(ToolDescriptor descriptor)
        where TTool : class
        where TView : Control, new()
    {
        Services.AddSingleton<TTool>();
        Services.AddTransient<TView>();
    }
}
