using System;
using System.Collections.Generic;
using System.ComponentModel;

using Bim4Everyone.RevitFiltration.Controls;

using dosymep.WPF.ViewModels;

using RevitClashDetective.Models.Interfaces;

namespace RevitClashDetective.ViewModels.FilterCreatorViewModels;
internal class FilterViewModel : BaseViewModel, IEquatable<FilterViewModel>, INamedEntity {
    private readonly string _id;
    private readonly IFilterContextParser _filterContextParser;
    private string _savedFilterContext;
    private string _name;
    private bool _modified;

    public FilterViewModel(
        string name,
        ILogicalFilterProvider filterProvider,
        IFilterContextParser filterContextParser = null) {
        FilterProvider = filterProvider ?? throw new ArgumentNullException(nameof(filterProvider));
        _filterContextParser = filterContextParser;
        _savedFilterContext = GetContext();
        _id = Guid.NewGuid().ToString();
        Name = name;
        Modified = false;
        PropertyChanged += OnModelPropertyChanged;
        if(_filterContextParser is not null) {
            FilterProvider.FilterContextChanged += OnFilterContextChanged;
        }
    }

    public string Name {
        get => _name;
        set => RaiseAndSetIfChanged(ref _name, value);
    }

    public bool Modified {
        get => _modified;
        private set => RaiseAndSetIfChanged(ref _modified, value);
    }

    /// <summary>
    /// Провайдер контекста фильтра, который пользователь настраивает в UI
    /// </summary>
    public ILogicalFilterProvider FilterProvider { get; }

    public void AcceptChanges() {
        _savedFilterContext = GetContext();
        Modified = false;
    }

    public override bool Equals(object obj) {
        return Equals(obj as FilterViewModel);
    }

    public override int GetHashCode() {
        return 539060726 + EqualityComparer<string>.Default.GetHashCode(_id);
    }

    public bool Equals(FilterViewModel other) {
        if(other is null) { return false; }
        return ReferenceEquals(this, other) || _id == other._id;
    }

    private void OnModelPropertyChanged(object sender, PropertyChangedEventArgs e) {
        if(e.PropertyName == nameof(Name)) {
            Modified = true;
        }
    }

    private void OnFilterContextChanged(object sender, FilterContextChangedEventArgs e) {
        if(!string.Equals(_savedFilterContext, GetContext(), StringComparison.CurrentCultureIgnoreCase)) {
            Modified = true;
        }
    }

    private string GetContext() {
        return _filterContextParser is not null && FilterProvider.CanGetFilter(out _)
            ? _filterContextParser.Serialize(FilterProvider.GetFilter())
            : null;
    }
}
