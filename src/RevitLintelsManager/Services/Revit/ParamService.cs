using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using Autodesk.Revit.DB;

using dosymep.Bim4Everyone;
using dosymep.Bim4Everyone.CustomParams;
using dosymep.Bim4Everyone.SimpleServices;
using dosymep.Revit;
using dosymep.SimpleServices;

using RevitLintelsManager.Enum;
using RevitLintelsManager.Models;
using RevitLintelsManager.Models.Configs;
using RevitLintelsManager.Struct;

namespace RevitLintelsManager.Services.Revit;

internal class ParamService(IRevitParamFactory revitParamFactory, ILoggerService loggerService) : IParamService {
    /// <inheritdoc />
    public bool WriteInstanceValue(FamilyInstance instance, LintelParameterValue value) {
        var parameter = FindMappedParameter(instance, null, value.Name);
        if(parameter is null
           || parameter.Element.Id != instance.Id
           || parameter.IsReadOnly
           || !HasExpectedType(parameter.Definition, parameter.StorageType, value.Kind)) {
            return false;
        }

        if(value.Kind == LintelParameterKind.LengthMm
           && value.LengthMm is double length) {
            instance.SetParamValue(value.Name, UnitUtils.ConvertToInternalUnits(length, UnitTypeId.Millimeters));
        } else if(value.Kind == LintelParameterKind.YesNo
                  && value.YesNo is bool flag) {
            instance.SetParamValue(
                value.Name,
                flag
                    ? 1
                    : 0);
        } else {
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public (IList<RevitParam> Parameters, IList<RevitParam> InstanceParameters) CreateRevitParams(
        Document document,
        FamilySymbol symbol,
        FamilyInstance instance) {
        var typeParams = CreateRevitParams(document, symbol)
            .ToArray();
        var instanceParams = instance is null
            ? GetFamilyInstanceParams(document, symbol.Family)
            : CreateRevitParams(document, instance)
                .ToArray();
        return (
            typeParams
                .Union(instanceParams)
                .ToArray(),
            instanceParams);
    }

    /// <inheritdoc />
    public RevitParam GetLintelParam(RevitFamily family, string paramName, StorageType storageType) {
        return family?.OrderedParams?
            .FirstOrDefault(param =>
                param.Name == paramName && param.StorageType == storageType);
    }

    /// <inheritdoc />
    public bool HasOpeningWidthParameter(RevitFamily family, string name) {
        if(HasLengthParameter(
               family.FamilySymbols
                   .First(),
               name)) {
            return true;
        }

        if(family.SampleInstance is { } instance) {
            return HasLengthParameter(instance, name);
        }

        // Без образца ширина может быть параметром экземпляра внутри определения семейства.
        return family.OrderedParams
            .Any(parameter =>
                parameter.Name == name && HasDataType(parameter, StorageType.Double, SpecTypeId.Length));
    }

    /// <inheritdoc />
    public RevitParam GetFixParam(
        LintelFamilyConfig lintelConfig,
        OpeningFamilyConfig openingConfig,
        string paramName) {
        if(lintelConfig?.RevitLintelFamily is null
           || openingConfig?.RevitOpeningFamily is null) {
            return null;
        }

        return GetCommonFixParams(
                new[] { lintelConfig.RevitLintelFamily }
                    .Concat(openingConfig.RevitOpeningFamily))
            .FirstOrDefault(param => param.Name == paramName);
    }

    /// <inheritdoc />
    public IEnumerable<RevitParam> GetCommonFixParams(IEnumerable<RevitFamily> families) {
        var familyArray = families
            .ToArray();
        if(familyArray.Length == 0) {
            return [];
        }

        return familyArray[0]
            .InstanceParams
            .Where(IsYesNo)
            .Where(param => familyArray
                .All(family => family.InstanceParams
                    .Any(other =>
                        other.Equals(param) && IsYesNo(other))))
            .OrderBy(param => param.Name)
            .ToArray();
    }

    /// <inheritdoc />
    public double? ReadLengthMm(Element instance, Element type, string name) {
        return ReadLengthMm(FindMappedParameter(instance, type, name));
    }

    /// <inheritdoc />
    public double? ReadOpeningHeadHeightMm(FamilyInstance instance) {
        return ReadLengthMm(instance.get_Parameter(BuiltInParameter.INSTANCE_HEAD_HEIGHT_PARAM));
    }

    /// <inheritdoc />
    public bool? ReadYesNo(Element instance, string name, bool? unsetValue = null) {
        var parameter = FindMappedParameter(instance, null, name);
        if(parameter is null
           || parameter.StorageType != StorageType.Integer
           || parameter.Definition.GetDataType() != SpecTypeId.Boolean.YesNo) {
            return null;
        }

        if(!parameter.HasValue) {
            return unsetValue;
        }

        return parameter.AsInteger() switch {
            0 => false,
            1 => true,
            _ => null
        };
    }

    /// <inheritdoc />
    public bool? ReadFixation(Element instance, string name) {
        return ReadYesNo(instance, name, false);
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<LintelParameterRole, LintelDefinitionParameter> ReadDefinitionParameters(
        Document familyDocument,
        IReadOnlyDictionary<LintelParameterRole, string> mappings) {
        var familyParameters = familyDocument.FamilyManager.GetParameters()
            .ToLookup(p => p.Definition.Name);
        return LintelParameterSpec.All
            .ToDictionary(
                spec => spec.Role,
                spec => {
                    mappings.TryGetValue(spec.Role, out string name);
                    var candidates = familyParameters[name]
                        .Take(2)
                        .ToArray();
                    if(candidates.Length != 1) {
                        return new LintelDefinitionParameter(
                            candidates.Length == 0
                                ? LintelParameterState.Missing
                                : LintelParameterState.Ambiguous,
                            false,
                            null);
                    }

                    var parameter = candidates[0];
                    return new LintelDefinitionParameter(
                        GetDefinitionState(parameter, spec),
                        parameter.IsInstance,
                        parameter.IsShared
                            ? parameter.GUID
                            : null);
                });
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<LintelParameterRole, LintelParameterFact> ReadLintelParameterFacts(
        Family family,
        IReadOnlyDictionary<LintelParameterRole, LintelDefinitionParameter> familyParameters,
        FamilyInstance sample,
        IReadOnlyDictionary<LintelParameterRole, string> mappings) {
        var project = family.Document;
        var bindings = new List<(InternalDefinition Definition, bool Instance)>();
        using var iterator = project.ParameterBindings.ForwardIterator();
        while(iterator.MoveNext()) {
            if(iterator.Key is InternalDefinition definition
               && iterator.Current is ElementBinding binding
               && binding.Categories.Contains(family.FamilyCategory)) {
                bindings.Add((definition, binding is InstanceBinding));
            }
        }

        var byName = bindings
            .ToLookup(item => item.Definition.Name);
        return new ReadOnlyDictionary<LintelParameterRole, LintelParameterFact>(
            LintelParameterSpec.All
                .ToDictionary(
                    spec => spec.Role,
                    spec => {
                        mappings.TryGetValue(spec.Role, out string name);
                        var projectParameters = byName[name]
                            .Take(2)
                            .ToArray();
                        var state = InspectParameter(spec, name, familyParameters[spec.Role], projectParameters);
                        return new LintelParameterFact(name, state);
                    }));

        // Метод учитывает состояние параметра семейства и проектные привязки с тем же именем.
        LintelParameterState InspectParameter(
            LintelParameterSpec spec,
            string name,
            LintelDefinitionParameter parameter,
            (InternalDefinition Definition, bool Instance)[] projectParameters) {
            if(parameter.State == LintelParameterState.Ambiguous
               || projectParameters.Length > 1) {
                return LintelParameterState.Ambiguous;
            }

            if(projectParameters.Length == 1) {
                (var definition, var instance) = projectParameters[0];
                if(parameter.State == LintelParameterState.Missing) {
                    return instance
                        ? InspectProjectInstance(sample, spec, name)
                        : LintelParameterState.Type;
                }

                if(!parameter.SharedId.HasValue
                   || project.GetElement(definition.Id) is not SharedParameterElement shared
                   || shared.GuidValue != parameter.SharedId
                   || instance != parameter.Instance) {
                    return LintelParameterState.Ambiguous;
                }
            }

            return parameter.State;
        }
    }

    /// <summary>Проверяет, что параметр имеет тип Да/Нет.</summary>
    public static bool IsYesNo(RevitParam parameter) {
        return HasDataType(parameter, StorageType.Integer, SpecTypeId.Boolean.YesNo);
    }

    // Сверяет способ хранения и тип данных определения параметра.
    private static bool HasDataType(RevitParam parameter, StorageType storageType, ForgeTypeId dataType) {
        if(parameter is null
           || parameter.StorageType != storageType) {
            return false;
        }

        try {
            return parameter.UnitType == dataType;
        } catch(ArgumentOutOfRangeException) {
            // Фабрика может создать параметр для встроенного ID с неизвестным типом данных.
            return false;
        }
    }

    // Проверяет все одноимённые параметры элемента, включая длину без заданного значения.
    private static bool HasLengthParameter(Element element, string name) {
        return element.GetParameters(name)
            .Any(parameter => parameter.StorageType == StorageType.Double
                              && parameter.Definition.GetDataType() == SpecTypeId.Length);
    }

    // Переводит доступную конечную длину из внутренних единиц в миллиметры.
    private static double? ReadLengthMm(Parameter parameter) {
        if(parameter?.HasValue != true
           || parameter.StorageType != StorageType.Double
           || parameter.Definition.GetDataType() != SpecTypeId.Length) {
            return null;
        }

        double value = parameter.AsDouble();
        return double.IsNaN(value) || double.IsInfinity(value)
            ? null
            : UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.Millimeters);
    }

    // У параметров типа, управляемых формулой и отчётных параметров разные причины недоступности.
    private static LintelParameterState GetDefinitionState(FamilyParameter parameter, LintelParameterSpec spec) {
        if(!parameter.IsInstance) {
            return LintelParameterState.Type;
        }

        if(!HasExpectedType(parameter.Definition, parameter.StorageType, spec.Kind)) {
            return LintelParameterState.Incompatible;
        }

        return parameter.IsReadOnly || parameter.IsReporting || parameter.IsDeterminedByFormula
            ? LintelParameterState.ReadOnly
            : LintelParameterState.Writable;
    }

    // У проектной привязки доступность записи для экземпляра проверяется только на фактическом образце.
    private static LintelParameterState InspectProjectInstance(
        FamilyInstance sample,
        LintelParameterSpec spec,
        string name) {
        if(sample is null) {
            return LintelParameterState.Unavailable;
        }

        if(sample.GetParameters(name).Count > 1) {
            return LintelParameterState.Ambiguous;
        }

        var parameter = FindMappedParameter(sample, null, name);
        if(parameter is null) {
            return LintelParameterState.Missing;
        }

        if(!HasExpectedType(parameter.Definition, parameter.StorageType, spec.Kind)) {
            return LintelParameterState.Incompatible;
        }

        return parameter.IsReadOnly
            ? LintelParameterState.ReadOnly
            : LintelParameterState.Writable;
    }

    // Для линейного параметра требуется Length, для флага — именно Yes/No, а не произвольное целое.
    private static bool HasExpectedType(Definition definition, StorageType storage, LintelParameterKind kind) {
        return kind == LintelParameterKind.LengthMm
            ? storage == StorageType.Double && definition.GetDataType() == SpecTypeId.Length
            : storage == StorageType.Integer && definition.GetDataType() == SpecTypeId.Boolean.YesNo;
    }

    // Неоднозначное имя не разрешается произвольно; тип используется только при отсутствии параметра экземпляра.
    private static Parameter FindMappedParameter(Element instance, Element type, string name) {
        if(string.IsNullOrEmpty(name)) {
            return null;
        }

        int instanceMatches = instance.GetParameters(name).Count;
        if(instanceMatches > 0) {
            return instanceMatches == 1
                ? instance.GetParam(name)
                : null;
        }

        return type?.GetParameters(name).Count == 1
            ? type.GetParam(name)
            : null;
    }

    // Создаёт каталог параметров элемента.
    private IEnumerable<RevitParam> CreateRevitParams(Document document, Element element) {
        return element.Parameters
            .Cast<Parameter>()
            .Select(parameter => TryCreateRevitParam(document, parameter.Id)
                                 ?? CreateCustomParam(parameter.Definition, parameter.StorageType))
            .ToArray();
    }

    // Создаёт параметр фабрикой Dosymep, если тип поддерживается.
    private RevitParam TryCreateRevitParam(Document document, ElementId parameterId) {
        if(!revitParamFactory.CanCreate(document, parameterId)) {
            return null;
        }

        try {
            return revitParamFactory.Create(document, parameterId);
        } catch(ArgumentOutOfRangeException) {
            return null;
        }
    }

    // Получает параметры экземпляров семейства и проектные привязки.
    private RevitParam[] GetFamilyInstanceParams(Document document, Family family) {
        var parameters = new List<RevitParam>();
        Document familyDocument = null;
        try {
            if(family.IsEditable) {
                familyDocument = document.EditFamily(family);
                parameters.AddRange(
                    familyDocument.FamilyManager.GetParameters()
                        .Where(parameter => parameter.IsInstance)
                        .Select(parameter => CreateFamilyParam(document, parameter)));
            }
        } catch(Exception ex) {
            loggerService.Warning(ex, family.Name);
        } finally {
            familyDocument?.Close(false);
        }

        var bindings = document.ParameterBindings.ForwardIterator();
        while(bindings.MoveNext()) {
            if(bindings.Current is InstanceBinding binding
               && binding.Categories.Contains(family.FamilyCategory)
               && bindings.Key is InternalDefinition definition) {
                var parameter = TryCreateRevitParam(document, definition.Id);
                if(parameter is not null) {
                    parameters.Add(parameter);
                }
            }
        }

        return parameters
            .Distinct()
            .ToArray();
    }

    // Разрешает общий параметр или создаёт описание параметра семейства.
    private RevitParam CreateFamilyParam(Document document, FamilyParameter parameter) {
        if(parameter.IsShared) {
            var sharedParameter = SharedParameterElement.Lookup(document, parameter.GUID);
            if(sharedParameter is not null) {
                var result = TryCreateRevitParam(document, sharedParameter.Id);
                if(result is not null) {
                    return result;
                }
            }
        }

        return CreateCustomParam(parameter.Definition, parameter.StorageType);
    }

    // Создаёт описание пользовательского параметра без записи в модель.
    private static RevitParam CreateCustomParam(Definition definition, StorageType storageType) {
        return new CustomParam(definition.Name) {
            Name = definition.Name,
            StorageType = storageType,
            UnitType = definition.GetDataType()
        };
    }
}
