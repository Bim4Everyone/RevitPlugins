using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Revit;
using dosymep.SimpleServices;

using RevitExceptions = Autodesk.Revit.Exceptions;

namespace RevitRoomExtrusion.Models;

internal class TempFamilyDocument(
    ILocalizationService localizationService, RevitRepository revitRepository, FamilyLoadOptions familyLoadOptions) {

    private sealed class ExtrusionFailures : IFailuresPreprocessor {
        public bool Rejected { get; private set; }

        /// <inheritdoc />
        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor) {
            var severity = accessor.GetSeverity();
            if(severity == FailureSeverity.Warning) {
                foreach(var warning in accessor.GetFailureMessages(FailureSeverity.Warning)) {
                    if(warning.GetFailureDefinitionId() == BuiltInFailures.InaccurateFailures.InaccurateSketchLine) {
                        accessor.DeleteWarning(warning);
                    }
                }
            }
            Rejected = severity == FailureSeverity.Error;
            return Rejected ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }
    }

    /// <summary>Строит семейство по помещениям одной отметки. Для пустого результата возвращает null.</summary>
    public FamilySymbol LoadFamily(
        string name, string templatePath, IEnumerable<RoomElement> rooms, double height, bool join,
        IDictionary<ElementId, RoomWarning> warnings) {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, name + ".rfa");
        Directory.CreateDirectory(directory);
        try {
            var document = revitRepository.Application.NewFamilyDocument(templatePath);
            try {
                double heightFt = UnitUtils.ConvertToInternalUnits(height, UnitTypeId.Millimeters);
                if(!BuildExtrusions(document, rooms, heightFt, join, warnings)) {
                    return null;
                }
                using var options = new SaveAsOptions();
                document.SaveAs(path, options);
            } finally {
                document.Close(false);
            }
            if(!revitRepository.Document.LoadFamily(path, familyLoadOptions, out var family) || family == null) {
                throw new InvalidOperationException(
                    localizationService.GetLocalizedString("FamilyDocument.LoadFailed", name));
            }
            var symbol = revitRepository.GetFamilySymbol(family);
            if(!symbol.IsActive) {
                symbol.Activate();
            }
            return symbol;
        } finally {
            DeleteTempFile(path, directory);
        }
    }

    // Готовит общую плоскость и передаёт на объединение только зафиксированные выдавливания.
    private bool BuildExtrusions(
        Document document, IEnumerable<RoomElement> rooms, double height, bool join,
        IDictionary<ElementId, RoomWarning> warnings) {
        string transactionName = localizationService.GetLocalizedString("FamilyDocument.TransactionName");
        SketchPlane sketchPlane;
        using(var setup = document.StartTransaction(transactionName)) {
            document.OwnerFamily.FamilyCategory = Category.GetCategory(document, BuiltInCategory.OST_Roads);
            using var plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
            sketchPlane = SketchPlane.Create(document, plane);
            EnsureCommitted(setup.Commit());
        }

        string materialName = localizationService.GetLocalizedString("FamilyDocument.MaterialName");
        var materialId = new FilteredElementCollector(document).OfClass(typeof(Material))
            .FirstOrDefault(material => material.Name.Equals(materialName, StringComparison.OrdinalIgnoreCase))?.Id;
        var extrusions = new Dictionary<ElementId, Extrusion>();
        foreach(var room in rooms) {
            var extrusion = TryCreateExtrusion(document, room, sketchPlane, height, transactionName);
            if(extrusion == null) {
                warnings.Add(room.Room.Id, RoomWarning.DamagedBoundary);
            } else {
                extrusions.Add(room.Room.Id, extrusion);
            }
        }
        if(extrusions.Count == 0) {
            return false;
        }
        if(materialId != null) {
            using var materials = document.StartTransaction(transactionName);
            foreach(var extrusion in extrusions.Values) {
                extrusion.SetParamValue(BuiltInParameter.MATERIAL_ID_PARAM, materialId);
            }
            EnsureCommitted(materials.Commit());
        }
        if(join && extrusions.Count > 1
            && !TryJoinExtrusions(document, extrusions.Values, sketchPlane, height, materialId, transactionName)) {
            foreach(var id in extrusions.Keys) {
                warnings.Add(id, RoomWarning.NotJoined);
            }
        }
        return true;
    }

    // Изолирует ошибку контура, в том числе обнаруженную Revit только при завершении транзакции.
    private Extrusion TryCreateExtrusion(
        Document document, RoomElement room, SketchPlane plane, double height, string transactionName) {
        using var transaction = document.StartTransaction(transactionName);
        var failures = ConfigureFailures(transaction);
        Extrusion extrusion;
        try {
            var profile = room.GetBoundaryArrArray();
            extrusion = document.FamilyCreate.NewExtrusion(true, profile, plane, height);
        } catch(Exception ex) when(IsGeometryFailure(ex)) {
            transaction.RollBack();
            return null;
        }
        return CommitExtrusion(transaction, failures) ? extrusion : null;
    }

    // При отказе объединения откатывает только замену исходных выдавливаний.
    private bool TryJoinExtrusions(
        Document document, IReadOnlyCollection<Extrusion> extrusions, SketchPlane plane, double height,
        ElementId materialId, string transactionName) {
        using var transaction = document.StartTransaction(transactionName);
        var failures = ConfigureFailures(transaction);
        try {
            var profiles = revitRepository.GetUnitedProfiles(extrusions);
            if(profiles.Count == 0) {
                transaction.RollBack();
                return false;
            }
            foreach(var profile in profiles) {
                var joined = document.FamilyCreate.NewExtrusion(true, profile, plane, height);
                if(materialId != null) {
                    joined.SetParamValue(BuiltInParameter.MATERIAL_ID_PARAM, materialId);
                }
            }
            document.Delete(extrusions.Select(extrusion => extrusion.Id).ToList());
        } catch(Exception ex) when(IsGeometryFailure(ex)) {
            transaction.RollBack();
            return false;
        }
        return CommitExtrusion(transaction, failures);
    }

    // NewExtrusion также выдаёт InternalException для соприкасающихся внутренних контуров.
    private static bool IsGeometryFailure(Exception exception) {
        return exception is RevitExceptions.ArgumentException
            || exception.GetType() == typeof(RevitExceptions.InvalidOperationException)
            || exception.GetType() == typeof(RevitExceptions.InternalException);
    }

    // Обрабатывает ошибки только внутри транзакции построения геометрии.
    private ExtrusionFailures ConfigureFailures(Transaction transaction) {
        var failures = new ExtrusionFailures();
        using var options = transaction.GetFailureHandlingOptions();
        transaction.SetFailureHandlingOptions(options.SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
        return failures;
    }

    // Отличает отклонённую геометрию от ошибки документа или отмены операции.
    private bool CommitExtrusion(Transaction transaction, ExtrusionFailures failures) {
        var status = transaction.Commit();
        if(status == TransactionStatus.RolledBack && failures.Rejected) {
            return false;
        }
        EnsureCommitted(status);
        return true;
    }

    // Прерывает загрузку, если обязательное изменение семейства не зафиксировано.
    private void EnsureCommitted(TransactionStatus status) {
        if(status != TransactionStatus.Committed) {
            throw new InvalidOperationException(localizationService.GetLocalizedString("FamilyDocument.BuildFailed"));
        }
    }

    // Удаляет только файл и временный каталог этого запуска.
    private void DeleteTempFile(string path, string directory) {
        try {
            File.Delete(path);
            Directory.Delete(directory);
        } catch(UnauthorizedAccessException) {
        } catch(IOException) {
        }
    }
}
