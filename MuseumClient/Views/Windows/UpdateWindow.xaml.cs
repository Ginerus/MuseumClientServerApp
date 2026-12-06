using MuseumClient.Services;
using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;

namespace MuseumClient.Views.Windows
{
    public partial class UpdateWindow : Window
    {
        private readonly UpdateInfo _update;
        private readonly UpdateService _service;
        private CancellationTokenSource? _cts;
        private bool _working;

        public UpdateWindow(UpdateInfo update, UpdateService service)
        {
            InitializeComponent();

            _update = update;
            _service = service;

            VersionText.Text =
                $"Доступна версия {update.Version}.\nУ вас установлена версия {UpdateService.CurrentVersion}.";

            var notes = (update.Notes ?? "").Trim();
            if (notes.Length > 1500)
                notes = notes.Substring(0, 1500) + "…";

            if (string.IsNullOrWhiteSpace(notes))
                NotesPanel.Visibility = Visibility.Collapsed;
            else
                NotesText.Text = notes;
        }

        private async void Primary_Click(object sender, RoutedEventArgs e)
        {
            // После ошибки основная кнопка превращается в «Закрыть».
            if (!_working && ErrorText.Visibility == Visibility.Visible)
            {
                Close();
                return;
            }

            await InstallAsync();
        }

        private void Secondary_Click(object sender, RoutedEventArgs e)
        {
            if (_working)
            {
                _cts?.Cancel(); // отмена загрузки
                return;
            }

            Close();
        }

        private async System.Threading.Tasks.Task InstallAsync()
        {
            _working = true;
            _cts = new CancellationTokenSource();

            TitleText.Text = "Обновление";
            NotesPanel.Visibility = Visibility.Collapsed;
            ErrorText.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;
            PrimaryButton.Visibility = Visibility.Collapsed;
            SecondaryButton.Content = "Отмена";
            StatusText.Text = "Загрузка…";
            Bar.Value = 0;

            try
            {
                var progress = new Progress<(string Stage, double Percent)>(p =>
                {
                    StatusText.Text = p.Stage == "Загрузка"
                        ? $"Загрузка… {p.Percent:0}%"
                        : p.Stage + "…";

                    Bar.IsIndeterminate = p.Stage != "Загрузка";
                    if (!Bar.IsIndeterminate)
                        Bar.Value = p.Percent;
                });

                var stagingDir = await _service.DownloadAndVerifyAsync(_update, progress, _cts.Token);

                // Дальше отменять нельзя: запускаем установку.
                SecondaryButton.IsEnabled = false;
                Bar.IsIndeterminate = true;
                StatusText.Text = "Установка. Программа перезапустится автоматически…";

                if (_service.LaunchUpdater(stagingDir))
                {
                    Application.Current.Shutdown();
                    return;
                }

                ShowError("Установка отменена: для обновления нужны права администратора.");
            }
            catch (OperationCanceledException)
            {
                _working = false;
                Close();
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
            }
        }

        private void ShowError(string message)
        {
            _working = false;

            TitleText.Text = "Не удалось обновить";
            ProgressPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;

            PrimaryButton.Content = "Закрыть";
            PrimaryButton.Visibility = Visibility.Visible;
            SecondaryButton.Visibility = Visibility.Collapsed;
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DragMove();
        }
    }
}
