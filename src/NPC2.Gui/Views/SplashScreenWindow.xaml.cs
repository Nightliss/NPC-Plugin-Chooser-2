using NPC2.Gui.ViewModels;
using ReactiveUI;
using System;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Windows;

namespace NPC2.Gui.Views
{
    public partial class SplashScreenWindow : Window, IViewFor<SplashScreenViewModel>
    {
        public SplashScreenWindow()
        {
            InitializeComponent();

            this.WhenActivated(disposables =>
            {
                ViewModel?.RequestOpen.RegisterHandler(_ =>
                {
                    this.Dispatcher.Invoke(Show);
                    _.SetOutput(Unit.Default);
                }).DisposeWith(disposables);

                ViewModel?.RequestClose.RegisterHandler(_ =>
                {
                    this.Dispatcher.Invoke(Close);
                    _.SetOutput(Unit.Default);
                }).DisposeWith(disposables);
            });
        }

        public SplashScreenViewModel? ViewModel
        {
            get => (SplashScreenViewModel?)DataContext;
            set => DataContext = value;
        }

        object? IViewFor.ViewModel
        {
            get => ViewModel;
            set => ViewModel = (SplashScreenViewModel?)value;
        }
    }
}