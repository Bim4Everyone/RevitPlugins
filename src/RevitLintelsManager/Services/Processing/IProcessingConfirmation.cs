namespace RevitLintelsManager.Services.Processing;

internal interface IProcessingConfirmation {
    /// <summary>Запрашивает согласие на указанные количества удаления и замены.</summary>
    /// <param name="deleteCount">Число согласуемых удалений.</param>
    /// <param name="replaceCount">Число согласуемых замен.</param>
    /// <returns>Пользователь подтвердил выполнение.</returns>
    bool Show(int deleteCount, int replaceCount);
}
