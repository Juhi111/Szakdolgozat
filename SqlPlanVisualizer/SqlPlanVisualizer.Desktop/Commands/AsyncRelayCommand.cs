using System.Windows.Input;

namespace SqlPlanVisualizer.Desktop.Commands
{
    /// <summary>
    /// Aszinkron műveletet futtató parancs, amely a végrehajtás idejére
    /// letiltja saját újbóli indítását.
    /// </summary>
    internal class AsyncRelayCommand : ICommand
    {
        private readonly Func<Task> _execute;

        private bool _isExecuting;

        public AsyncRelayCommand(Func<Task> execute)
        {
            ArgumentNullException.ThrowIfNull(execute);
            _execute = execute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter)
        {
            return !_isExecuting;
        }

        private void RaiseCanExecuteChanged()
        {
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }

        public async void Execute(object? parameter)
        {
            if (!CanExecute(parameter))
                return;

            _isExecuting = true;
            RaiseCanExecuteChanged();

            try
            {
                await _execute();
            }
            finally
            {
                _isExecuting = false;
                RaiseCanExecuteChanged();
            }
        }
    }
}
