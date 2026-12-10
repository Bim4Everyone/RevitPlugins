using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;

using dosymep.Revit;
using dosymep.SimpleServices;

namespace RevitRoomExtrusion.Models;

internal class InstanceManager(
    ILocalizationService localizationService, RevitRepository revitRepository, TempFamilyDocument familyDocument) {

    /// <summary>Загружает и размещает семейства по отметкам и возвращает предупреждения построения.</summary>
    public IReadOnlyDictionary<ElementId, RoomWarning> CreateInstances(
        IReadOnlyCollection<Room> rooms, string familyName, double height, bool join, string templatePath) {
        var warnings = new Dictionary<ElementId, RoomWarning>();
        var names = revitRepository.GetFamilyNames();
        string transactionName = localizationService.GetLocalizedString("InstanceManager.TransactionName");
        using var transaction = revitRepository.Document.StartTransaction(transactionName);
        var view = revitRepository.GetView3D(familyName);
        var groups = rooms.Select(room => new RoomElement(revitRepository, room, view))
            .GroupBy(room => room.GetCleanFloorLocationPoint());
        bool placed = false;
        foreach(var group in groups) {
            if(group.Key is not int elevation) {
                continue;
            }

            string baseName = localizationService.GetLocalizedString(
                "FamilyDocument.FamilyName", familyName, elevation);
            string availableName = baseName;
            for(int suffix = 1; !names.Add(availableName); suffix++) {
                availableName = $"{baseName}_{suffix}";
            }
            var symbol = familyDocument.LoadFamily(availableName, templatePath, group, height, join, warnings);
            if(symbol != null) {
                var firstRoom = group.First(room =>
                    !warnings.TryGetValue(room.Room.Id, out var warning) || warning == RoomWarning.NotJoined);
                PlaceFamilyInstance(symbol, firstRoom, elevation);
                placed = true;
            }
        }
        if(!placed) {
            transaction.RollBack();
        } else if(transaction.Commit() != TransactionStatus.Committed) {
            throw new InvalidOperationException(localizationService.GetLocalizedString("InstanceManager.Failed"));
        }
        return warnings;
    }

    // Размещает семейство относительно исходной отметки успешно построенного помещения.
    private void PlaceFamilyInstance(FamilySymbol symbol, RoomElement room, int elevation) {
        double elevationFt = UnitUtils.ConvertToInternalUnits(elevation, UnitTypeId.Millimeters);
        double height = elevationFt - room.GetOriginalLocationPoint() + revitRepository.GetBasePointLocation();
        revitRepository.Document.Create.NewFamilyInstance(new XYZ(0, 0, height), symbol, StructuralType.NonStructural);
    }
}
