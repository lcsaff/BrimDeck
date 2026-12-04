internal static class Checks
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args is ["custom-plugin-input-probe",var probeOutput])return CustomPluginViewChecks.RunInputProbe(probeOutput);
        if(args is ["custom-plugin-view-lifecycle",var lifeOutput,var lifeExamples,var lifeHost])return CustomPluginViewChecks.Run(lifeOutput,lifeExamples,lifeHost,true);
        if (args is ["custom-view-composition", var compositionOutput]) return CustomViewCompositionChecks.Run(compositionOutput);
        if (args is ["custom-plugin-view", var customOutput]) return CustomPluginViewChecks.Run(customOutput);
        if (args is ["custom-plugin-view", var customEvidence,var customExamples,var sealedCustomHost]) return CustomPluginViewChecks.Run(customEvidence,customExamples,sealedCustomHost);
        if (args is ["external-plugin-presentation-model", var modelOutput]) return ExternalPluginPresentationChecks.RunModel(modelOutput);
        if (args is ["external-plugin-presentation", var nativeOutput]) return ExternalPluginPresentationChecks.Run(nativeOutput);
        if (args is ["external-navigation-icon", var plugin, var comparison, var iconOutput])
            return ExternalNavigationIconChecks.Run(plugin, comparison, iconOutput);
        if (args is ["external-navigation-dot", var dotPlugin, var dotComparison, var dotOutput])
            return ExternalNavigationIconChecks.Run(dotPlugin, dotComparison, dotOutput, expectIcon: false);
        if (args is ["third-party-page"]) return ThirdPartyPageChecks.Run();
        if (args is ["plugin-management", var managementHost]) return ThirdPartyPageChecks.Run(managementOnly: true, builtHost: managementHost);
        if (args is ["hy-mt2-repair", var brokenHyPackage, var repairedHyPackage]) return HyMt2RepairChecks.Run(brokenHyPackage, repairedHyPackage);
        if(args is ["music-idle-demand",var idleHost,var idleOutput])return MusicIdleDemandChecks.Run(idleHost,idleOutput);
        if(args is ["interactive-preview",var previewHost,var previewOutput])return InteractivePreviewChecks.Run(previewHost,previewOutput);
        if(args is ["notice-questions",var questionHost])return NoticeQuestionChecks.Run(questionHost);
        if (args is ["prompt-lease" or "native-wheel"])
        {
            System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) =>
            {
                string path = System.IO.Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
                return System.IO.File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            return args[0]=="native-wheel"?NativeWheelChecks.Run():PromptLeaseChecks.Run();
        }
        // "line [folder]": the collapsed row's midline and baseline, measured on its parts drawn offscreen (CompactLineChecks).
        if (args is ["release-zips" or "restart-zips" or "preview-zips", var packages, var dataDirectory])
            return StandaloneReleaseChecks.Run(args[0], packages, dataDirectory);
        if (args is ["clock-baseline" or "clock-rollback" or "clock-fresh" or "clock-legacy" or "clock-upgrade" or "clock-disabled" or "clock-reinstalled",
            var release, var clockData, var evidence]) return ClockReleaseChecks.Run(args[0], release, clockData, evidence);
        if (args is ["line", ..]) return CompactLineChecks.Run(args.Length > 1 ? args[1] : null);
        // "rings": the round marks' circles and faces at their middles (RoundMarkChecks).
        if (args is ["rings", ..]) return RoundMarkChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["official-host", "shelf" or "sync" or "monitor" or "devices" or "music" or "agent" or "agenda" or "mail" or "default" or "empty" or "clock" or "disabled" or "cycle" or "rules" or "themes" or "weather" or "notices" or "usage" or "compact-quota" or "hot-plug", var host]) return OfficialHostChecks.Run(args[1], host);
        if (args is ["business", "install" or "restart" or "remove", var data]) return BusinessFixtureChecks.Run(args[1], data);
        if (args is ["usage-settings-render",var usageSettingsHost,var usageSettingsOutput]) return SettingsParityChecks.Run(usageSettingsOutput,usageSettingsHost,false,true);
        if (args is ["settings-lifecycle",var lifecycleHost]) return SettingsParityChecks.Run("settings-lifecycle",lifecycleHost,true);
        if (args is ["toolbar-integration" or "--toolbar-integration", var toolbarHost]) return ToolbarIntegrationChecks.Run(toolbarHost);
        if (args is ["hosted-navigation", var navigationHost]) return ToolbarIntegrationChecks.Run(navigationHost, navigationOnly: true);
        if (args is ["settings-parity"]) return SettingsParityChecks.Run();
        if (args is ["settings-render", var renderSettings]) return SettingsParityChecks.Run(renderSettings);
        if (args is ["full-settings-render", var settingsHost, var settingsOutput]) return SettingsParityChecks.Run(settingsOutput, settingsHost);
        if (args is ["settings-navigation-search", var searchSettingsHost, var searchSettingsOutput])
            return SettingsParityChecks.Run(searchSettingsOutput, searchSettingsHost, navigationSearch: true);
        if (args is ["panel-render", var panelHost, var renderPanel]) return PanelVisualChecks.Run(panelHost, renderPanel);
        if (args is ["prompt-render", var promptHost, var renderPrompt]) return PanelVisualChecks.Run(promptHost, renderPrompt, promptsOnly: true);
        if (args is ["prompt-motion-render", var motionHost, var renderMotion]) return PanelVisualChecks.Run(motionHost, renderMotion, promptsOnly: true, promptMotion: true);
        if (args is ["music-render", var musicHost, var renderMusic]) return PanelVisualChecks.Run(musicHost, renderMusic, musicOnly: true);
        if (args is ["attention-render", var attentionHost, var renderAttention])
            return PanelVisualChecks.Run(attentionHost, renderAttention, attentionOnly: true);
        if (args is ["search-motion-render", var searchHost, var renderSearch])
            return PanelVisualChecks.Run(searchHost, renderSearch, searchMotion: true);
        if (args is ["notice-addon-host", var addonHost, var renderAddon])
            return PanelVisualChecks.Run(addonHost, renderAddon, noticeAddonOnly: true);
        if (args is ["notice-focus",var focusHost,var focusOutput]) return NoticeFocusVisualChecks.Run(focusHost,focusOutput);
        if (args is ["theme-parity", var themeHost]) return ThemeParityChecks.Run(themeHost);
        if (args is ["settings-relaunch", var relaunchData, var relaunchInstall, var relaunchSuffix]) return SettingsParityChecks.Relaunch(relaunchData, relaunchInstall, relaunchSuffix);
        if (args is ["shared-notice-pipe"]) return SharedNoticePipeChecks.Run().GetAwaiter().GetResult();
        if (args is ["weather-preview"]) return WeatherPreviewChecks.Run();
        return OfficialHostChecks.Run("default", AppContext.BaseDirectory);
    }
}
