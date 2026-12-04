using System;
using System.Collections.Generic;
using System.Linq;

using dosymep.Bim4Everyone.SimpleServices;
using dosymep.SimpleServices;

using RevitClashDetective.Models.Clashes;
using RevitClashDetective.Models.Interfaces;

namespace RevitClashDetective.Models.ClashDetection;
internal class ClashDetector {
    public const string DefaultNamePrefix = "Конфликт";
    private readonly RevitRepository _revitRepository;
    private readonly IEnumerable<IProvider> _mainDocProviders;
    private readonly IEnumerable<IProvider> _otherProviders;

    public ClashDetector(
        RevitRepository revitRepository,
        IEnumerable<IProvider> mainDocProviders,
        IEnumerable<IProvider> otherProviders) {
        _revitRepository = revitRepository;
        _mainDocProviders = mainDocProviders;
        _otherProviders = otherProviders;
    }

    [Obsolete("Use FindClashes(IProgressDialogFactory) instead.")]
    public List<ClashModel> FindClashes() {
        return FindClashesCore(null);
    }

    public List<ClashModel> FindClashes(IProgressDialogFactory progressDialogFactory) {
        if(progressDialogFactory is null) {
            throw new ArgumentNullException(nameof(progressDialogFactory));
        }
        return FindClashesCore(progressDialogFactory);
    }

    private List<ClashModel> FindClashesCore(IProgressDialogFactory progressDialogFactory) {
        List<ClashModel> clashes = [];
        foreach(var mainProvider in _mainDocProviders) {
            foreach(var provider in _otherProviders) {
                var providerClashDetector = new ProvidersClashDetector(_revitRepository, mainProvider, provider);
                clashes.AddRange(progressDialogFactory is null
                    ? providerClashDetector.GetClashes(ServicesProvider.GetPlatformService<IProgressDialogFactory>())
                    : providerClashDetector.GetClashes(progressDialogFactory));
            }
        }

        clashes = clashes.Distinct().ToList();
        for(int i = 0; i < clashes.Count; i++) {
            clashes[i].Name = $"{DefaultNamePrefix}{i + 1}";
        }

        return clashes;
    }
}
