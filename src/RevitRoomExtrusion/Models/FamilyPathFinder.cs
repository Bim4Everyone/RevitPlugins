using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.SimpleServices;

namespace RevitRoomExtrusion.Models;
internal class FamilyPathFinder {
    private readonly ILocalizationService _localizationService;
    private readonly RevitRepository _revitRepository;

    private readonly string _familyTemplatePath;
    private readonly string _familyName;
    private readonly string _defaultFamilyPath;
    private readonly string _corporateFamilyPath;
    private readonly string _settingsPath =
        @"W:\Проектный институт\Отд.стандарт.BIM и RD\BIM-Ресурсы\5-Надстройки\Bim4Everyone\A101\";

    public FamilyPathFinder(
    ILocalizationService localizationService,
    RevitRepository revitRepository) {
        _localizationService = localizationService;
        _revitRepository = revitRepository;
        _familyTemplatePath = _revitRepository.Application.FamilyTemplatePath;
        _familyName = _localizationService.GetLocalizedString("FamilyDocument.TemplateFamilyName");
        _defaultFamilyPath = GetDefaultFamilyTemplatePath();
        _corporateFamilyPath = GetCorporateFamilyTemplatePath();
    }

    public bool CheckFamilyTemplatePath(out string path, out string fam) {
        path = _familyTemplatePath;
        fam = _familyName;
        return File.Exists(_defaultFamilyPath) || File.Exists(_corporateFamilyPath);
    }

    /// <summary>Возвращает локальную копию выбранного шаблона в формате запущенной версии Revit.</summary>
    public string GetFamilyTemplatePath() {
        string sourcePath = File.Exists(_defaultFamilyPath) ? _defaultFamilyPath : _corporateFamilyPath;
        using var source = File.OpenRead(sourcePath);
        using var sha = SHA256.Create();
        string hash = BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "");
        string version = _revitRepository.Application.VersionNumber;
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "dosymep", nameof(RevitRoomExtrusion), version, "FamilyTemplates");
        string cachedPath = Path.Combine(directory, hash + ".rft");
        if(File.Exists(cachedPath)) {
            return cachedPath;
        }

        using var mutex = new Mutex(false, $"{nameof(RevitRoomExtrusion)}-{version}-{hash}");
        try {
            mutex.WaitOne();
        } catch(AbandonedMutexException) {
            // После аварийного завершения другого процесса блокировка переходит к текущему.
        }
        try {
            if(!File.Exists(cachedPath)) {
                Directory.CreateDirectory(directory);
                source.Position = 0;
                PrepareTemplate(source, cachedPath);
            }
            return cachedPath;
        } finally {
            mutex.ReleaseMutex();
        }
    }

    // Публикует готовый RFT только после успешного сохранения и закрытия документа.
    private void PrepareTemplate(Stream source, string cachedPath) {
        string directory = Path.GetDirectoryName(cachedPath);
        string name = Guid.NewGuid().ToString("N");
        string copyPath = Path.Combine(directory, name + ".rft");
        string upgradedPath = Path.Combine(directory, name + ".upgraded.rft");
        try {
            using(var copy = File.Create(copyPath)) {
                source.CopyTo(copy);
            }
            bool isCurrent;
            using(var info = BasicFileInfo.Extract(copyPath)) {
                isCurrent = info.IsSavedInCurrentVersion;
            }
            if(isCurrent) {
                File.Move(copyPath, cachedPath);
            } else {
                var document = _revitRepository.Application.OpenDocumentFile(copyPath);
                try {
                    document.SaveAs(upgradedPath);
                } finally {
                    document.Close(false);
                }
                File.Move(upgradedPath, cachedPath);
            }
        } finally {
            File.Delete(copyPath);
            File.Delete(upgradedPath);
        }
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
