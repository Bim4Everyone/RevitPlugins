using System.Collections.Generic;
using System.ComponentModel;

using Autodesk.Revit.DB;

using RevitClashDetective.Models.Clashes;

using RevitClashDetective.ViewModels.Navigator.ClashList;

namespace RevitClashDetective.ViewModels.Navigator;

internal interface IClashViewModel : INotifyPropertyChanged, ICommentable {
    ClashStatus ClashStatus { get; set; }

    long FirstIdValue { get; }

    long SecondIdValue { get; }

    ClashChunk Chunk { get; set; }

    string ClashStatusName { get; }

    string ClashName { get; set; }

    ElementId FirstId { get; }

    string FirstTypeName { get; }

    string FirstFamilyName { get; }

    string FirstDocumentName { get; }

    string FirstLevel { get; }

    string FirstCategory { get; }

    ElementId SecondId { get; }

    string SecondTypeName { get; }

    string SecondFamilyName { get; }

    string SecondLevel { get; }

    string SecondDocumentName { get; }

    string SecondCategory { get; }

    /// <summary>
    /// Процент пересечения относительно объема первого элемента коллизии
    /// </summary>
    double FirstElementIntersectionPercentage { get; }

    /// <summary>
    /// Процент пересечения относительно объема второго элемента коллизии
    /// </summary>
    double SecondElementIntersectionPercentage { get; }

    /// <summary>
    /// Объем пересечения в м3
    /// </summary>
    double IntersectionVolume { get; }

    /// <summary>
    /// Объем первого элемента в м3
    /// </summary>
    double FirstElementVolume { get; }

    /// <summary>
    /// Объем второго элемента в м3
    /// </summary>
    double SecondElementVolume { get; }

    /// <summary>
    /// Флаг, обозначающий, что в коллизии находится какая-то ошибка
    /// </summary>
    bool ClashDataIsValid { get; }

    /// <summary>
    /// Флаг, обозначающий, что пользователь переходил к этой коллизии в модели.
    /// </summary>
    bool Visited { get; set; }

    /// <summary>
    /// Значения дополнительных параметров первого элемента коллизии в порядке названий параметров
    /// </summary>
    IReadOnlyList<string> FirstElementParamValues { get; }

    /// <summary>
    /// Значения дополнительных параметров второго элемента коллизии в порядке названий параметров
    /// </summary>
    IReadOnlyList<string> SecondElementParamValues { get; }

    /// <summary>
    /// Дополнительные параметры обоих элементов коллизии
    /// </summary>
    IReadOnlyList<ElementParamViewModel> ElementParams { get; }

    /// <summary>
    /// Первый элемент, участвующий в коллизии
    /// </summary>
    /// <exception cref="System.NotSupportedException">Исключение, если первого элемента нет</exception>
    ElementModel GetFirstElement();

    /// <summary>
    /// Второй элемент, участвующий в коллизии
    /// </summary>
    /// <exception cref="System.NotSupportedException">Исключение, если первого второго нет</exception>
    ElementModel GetSecondElement();

    /// <summary>
    /// Возвращает все элементы, участвующие в коллизии
    /// </summary>
    /// <returns></returns>
    ICollection<ElementModel> GetElements();

    /// <summary>
    /// Назначает значения дополнительных параметров обоих элементов коллизии
    /// </summary>
    /// <param name="paramNames">Названия параметров</param>
    void SetElementParams(string[] paramNames);
}
