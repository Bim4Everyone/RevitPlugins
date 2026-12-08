using System;

using Ninject;
using Ninject.Syntax;

using Wpf.Ui.Abstractions;

namespace RevitLintelsManager.Services.Settings;

internal sealed class NavigationViewPageProvider(IResolutionRoot resolutionRoot) : INavigationViewPageProvider {
    /// <inheritdoc />
    public object GetPage(Type pageType) {
        return resolutionRoot.Get(pageType);
    }
}
