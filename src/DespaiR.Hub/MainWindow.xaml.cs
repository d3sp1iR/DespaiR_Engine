using System.Windows;
using Microsoft.Win32;

namespace DespaiR.Hub;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private void CreateProjectClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("Мастер создания проекта будет доступен после установки совместимой версии DespaiR Engine.\n\nЭтот каркас намеренно не создаёт файлы без подтверждённого движка.", "Создание проекта", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OpenProjectClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Открыть локальный project.json",
            Filter = "Проект DespaiR (project.json)|project.json|Все файлы|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
            MessageBox.Show($"Файл выбран:\n{dialog.FileName}\n\nИмпорт и запуск редактора появятся в следующем этапе.", "Локальный проект", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
