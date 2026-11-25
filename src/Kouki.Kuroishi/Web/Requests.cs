namespace Kouki.Kuroishi.Web;

/// <summary>Частичное обновление задачи.</summary>
public sealed record TaskPatchRequest(string? Status = null, string? Title = null, int? Priority = null);

/// <summary>Создание задачи с дашборда.</summary>
/// <param name="Text">Формулировка задачи.</param>
/// <param name="ParentId">Родительская задача, если создаётся подзадача.</param>
/// <param name="Priority">Приоритет: 1, 2 или 3; <c>null</c> — по умолчанию.</param>
public sealed record TaskCreateRequest(string? Text = null, Guid? ParentId = null, int? Priority = null);

/// <summary>Перенос карточки в колонку и на позицию.</summary>
/// <param name="Status">Целевой статус; обязателен.</param>
/// <param name="Position">Позиция в колонке, начиная с нуля.</param>
public sealed record TaskMoveRequest(string? Status = null, int? Position = null);
