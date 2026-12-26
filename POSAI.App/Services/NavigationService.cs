using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace POSAI.App.Services;

/// <summary>
/// ViewModel-first navigation service. Maps ViewModel types to View types via DataTemplates.
/// </summary>
public interface INavigationService
{
    object? CurrentViewModel { get; }
    event Action<object?>? CurrentViewModelChanged;
    void NavigateTo<TViewModel>() where TViewModel : ObservableObject;
    void NavigateTo(Type viewModelType);
    void GoBack();
    bool CanGoBack { get; }
}

public sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _services;
    private readonly Stack<object> _history = new();
    private object? _currentViewModel;

    public NavigationService(IServiceProvider services) => _services = services;

    public object? CurrentViewModel => _currentViewModel;
    public event Action<object?>? CurrentViewModelChanged;
    public bool CanGoBack => _history.Count > 0;

    public void NavigateTo<TViewModel>() where TViewModel : ObservableObject
        => NavigateTo(typeof(TViewModel));

    public void NavigateTo(Type viewModelType)
    {
        if (_currentViewModel != null)
            _history.Push(_currentViewModel);

        _currentViewModel = _services.GetRequiredService(viewModelType);
        CurrentViewModelChanged?.Invoke(_currentViewModel);
    }

    public void GoBack()
    {
        if (_history.Count == 0) return;

        _currentViewModel = _history.Pop();
        CurrentViewModelChanged?.Invoke(_currentViewModel);
    }
}