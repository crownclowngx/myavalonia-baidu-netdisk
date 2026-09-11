using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using MyAvaloniaManagement.PluginSdk;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Standalone;

/// <summary>Standalone 只复用真实模块组合，不模拟 manifest、Dock 或 Host 状态机。</summary>
internal sealed class PreviewPluginRegistration : IPluginRegistration, IPluginIconRegistration
{
    // V6.1：预览/测试只保留本次组合的纯图标数据；不使用 Host 的全局注册表或缓存。
    // 对重复名称和非法名称直接报错，避免预览吞掉正式 Host 会拒绝的声明。
    private readonly Dictionary<string, VectorIconDefinition> _previewIcons = new(StringComparer.Ordinal);
    public string AddIcon(string localName, VectorIconDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (localName is null || !System.Text.RegularExpressions.Regex.IsMatch(localName, @"\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z"))
            throw new ArgumentException("图标名称必须使用小写字母、数字及单个连字符分段。", nameof(localName));
        var reference = $"plugin:{PluginId.Value}/{localName}";
        _previewIcons.Add(reference, definition);
        return reference;
    }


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
