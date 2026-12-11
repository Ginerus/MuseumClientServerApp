using MuseumClient.Views.Windows;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MuseumClient.Services
{
    /// <summary>
    /// Связывает UpdateService с интерфейсом: проверка при запуске,
    /// периодическая проверка и ручная проверка из настроек.
    /// </summary>
    public static class UpdateUiService
    {
        private static readonly UpdateService Service = new();
        private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

        private static DispatcherTimer? _timer;
        private static bool _busy;
        private static Version? _dismissedVersion;

        private static UpdateInfo? _available;

        /// <summary>Найденное, но ещё не установленное обновление (null — обновлений нет).</summary>
        public static UpdateInfo? AvailableUpdate
        {
            get => _available;
            private set
            {
                _available = value;
                AvailableUpdateChanged?.Invoke();
            }
        }

        /// <summary>Срабатывает, когда появилось или пропало доступное обновление.</summary>
        public static event Action? AvailableUpdateChanged;

        /// <summary>Открыть окно установки для уже найденного обновления (кнопка в меню).</summary>
        public static void ShowAvailableUpdate()
        {
            var update = AvailableUpdate;
            if (update == null)
                return;

            var window = new UpdateWindow(update, Service)
            {
                Owner = Application.Current.MainWindow
            };

            window.ShowDialog();
        }

        /// <summary>Вызывается один раз после открытия главного окна.</summary>
        public static async void StartBackgroundChecks()
        {
            await Task.Delay(StartupDelay);
            await CheckAsync(silent: true);

            _timer = new DispatcherTimer { Interval = CheckInterval };
            _timer.Tick += async (_, _) => await CheckAsync(silent: true);
            _timer.Start();
        }

        /// <summary>
        /// silent = true: молчим, если обновлений нет или нет сети.
        /// silent = false: пользователь нажал кнопку — отвечаем в любом случае.
        /// </summary>
        public static async Task CheckAsync(bool silent)
        {
            if (_busy)
                return;

            _busy = true;

            try
            {
                UpdateInfo? update;

                try
                {
                    update = await Service.CheckAsync();
                }
                catch (Exception ex)
                {
                    if (!silent)
                        InfoService.Show($"Не удалось проверить обновления:\n{ex.Message}");
                    return;
                }

                // Запоминаем результат: по нему в меню показывается кнопка «Обновить»,
                // даже если пользователь закрыл окно обновления
                AvailableUpdate = update;

                if (update == null)
                {
                    if (!silent)
                        InfoService.Show("У вас установлена последняя версия.");
                    return;
                }

                // Автопроверка не должна надоедать: если пользователь уже ответил
                // «Позже» на эту версию, не спрашиваем снова до перезапуска.
                if (silent && _dismissedVersion == update.Version)
                    return;

                var window = new UpdateWindow(update, Service)
                {
                    Owner = Application.Current.MainWindow
                };

                window.ShowDialog();

                _dismissedVersion = update.Version;
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
