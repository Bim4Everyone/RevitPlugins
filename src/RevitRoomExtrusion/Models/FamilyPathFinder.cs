using System;
using System.IO;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;

namespace RevitRoomExtrusion.Models;
internal class FamilyPathFinder {
    private readonly RevitRepository _revitRepository;

    private readonly string _familyTemplatePath;
    private readonly string _familyName;
    private readonly string _defaultFamilyPath;
    private readonly string _corporateFamilyPath;
    private const string _settingsPath = @"W:\Проектный институт\Отд.стандарт.BIM и RD\BIM-Ресурсы\5-Надстройки\Bim4Everyone\A101\";

    public FamilyPathFinder(
    ILocalizationService localizationService,
    RevitRepository revitRepository) {
        _revitRepository = revitRepository;
        _familyTemplatePath = _revitRepository.Application.FamilyTemplatePath;
        _familyName = localizationService.GetLocalizedString("FamilyDocument.TemplateFamilyName");
        _defaultFamilyPath = GetDefaultFamilyTemplatePath();
        _corporateFamilyPath = GetCorporateFamilyTemplatePath();
    }

    public bool CheckFamilyTemplatePath(out string path, out string fam) {
        path = _familyTemplatePath;
        fam = _familyName;
        return File.Exists(_defaultFamilyPath) || File.Exists(_corporateFamilyPath);
    }

    /// <summary>Готовит временный шаблон для всех отметок и удаляет его после построения семейств.</summary>
    public TResult WithTemporaryTemplate<TResult>(Func<string, TResult> buildFamilies) {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            string templatePath = PrepareTemplate(directory);
            return buildFamilies(templatePath);
        } finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Копирует исходный RFT и при необходимости сохраняет его в формате запущенной версии Revit.
    private string PrepareTemplate(string directory) {
        string sourcePath = File.Exists(_defaultFamilyPath) ? _defaultFamilyPath : _corporateFamilyPath;
        string copyPath = Path.Combine(directory, "source.rft");
        using(var source = File.OpenRead(sourcePath))
        using(var copy = File.Create(copyPath)) {
            source.CopyTo(copy);
        }
        using(var info = BasicFileInfo.Extract(copyPath)) {
            if(info.IsSavedInCurrentVersion) {
                return copyPath;
            }
        }

        string upgradedPath = Path.Combine(directory, "upgraded.rft");
        var document = _revitRepository.Application.OpenDocumentFile(copyPath);
        try {
            document.SaveAs(upgradedPath);
        } finally {
            document.Close(false);
        }
        return upgradedPath;
    }

    private string GetDefaultFamilyTemplatePath() {
        return Path.Combine(
            _familyTemplatePath,
            _familyName);
    }

    private string GetCorporateFamilyTemplatePath() {
        return Path.Combine(
            _settingsPath,
            ModuleEnvironment.RevitVersion,
            nameof(RevitRoomExtrusion),
            "Families",
            _familyName);
    }
}
