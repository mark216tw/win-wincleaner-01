using System.Windows;

namespace Com.WinCleaner.Services.Interfaces;

public interface IWindowStateService
{
    void Restore(Window window);
    void Save(Window window);
}
