using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Controls;
using DLsiteMetadata.Proxy;
using JetBrains.Annotations;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;

namespace DLsiteMetadata;

[UsedImplicitly]
public class DLsiteMetadataPlugin : MetadataPlugin
{
    private static readonly ILogger Logger = LogManager.GetLogger();
    private readonly IPlayniteAPI _playniteApi;

    public DLsiteMetadataPlugin(IPlayniteAPI api) : base(api)
    {
        _playniteApi = api;
        VpnGateProxyManager.SetDataDirectory(Path.Combine(GetPluginUserDataPath(), "proxygate"));
        Settings = new DLsiteMetadataSettingsViewModel(this);
        Properties = new MetadataPluginProperties
        {
            HasSettings = true
        };
    }

    private DLsiteMetadataSettingsViewModel Settings { get; }

    public override Guid Id { get; } = Guid.Parse("db03c8d9-645a-4359-aafb-01cda945f301");

    public override List<MetadataField> SupportedFields { get; } =
    [
        MetadataField.AgeRating,
        MetadataField.BackgroundImage,
        MetadataField.CommunityScore,
        MetadataField.CoverImage,
        MetadataField.Description,
        MetadataField.Developers,
        MetadataField.Features,
        MetadataField.Genres,
        MetadataField.Icon,
        MetadataField.Links,
        MetadataField.Name,
        MetadataField.Publishers,
        MetadataField.ReleaseDate,
        MetadataField.Series,
        MetadataField.Tags
    ];

    public override string Name => "DLsite";

    public override OnDemandMetadataProvider GetMetadataProvider(MetadataRequestOptions options)
    {
        return new DLsiteMetadataProvider(_playniteApi, options, Settings.Settings);
    }

    public override ISettings GetSettings(bool firstRunSettings)
    {
        return Settings;
    }

    public override UserControl GetSettingsView(bool firstRunSettings)
    {
        return new DLsiteMetadataSettingsView();
    }

    public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
    {
        base.OnApplicationStarted(args);
        if (Settings.Settings.EnableJapaneseVpnFallback)
            VpnGateProxyManager.WarmUpInBackground(Logger);
    }

    public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
    {
        ProxyHelper.ClearBridges();
        base.OnApplicationStopped(args);
    }
}