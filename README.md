# kouki-module-kuroishi

Доменный модуль хранения Kouki (`id: "kuroishi"`, T168): задачи (CRUD + Vikunja), напоминания и вопросы.
Приём фраз (`intake`, `/api/classify`), голосовой приём (`/api/voice`), слух/TTS и команда `ask` живут в [`modules/kouki-module-un`](../kouki-module-un/README.md).

## Возможности

- **Точка входа:** `Kouki.Kuroishi.Web.KuroishiModule` (`module.json`: `id: "kuroishi"`, `capabilities.db: "own"`, `auth: "host"`).
- **Команды (`Public | Api | Mcp`):**
  - Задачи: `add_task`, `list_tasks`, `complete_task`, `get_task`, `patch_task`, `move_task`, `delete_task_cascade`, `delete_task_detach` (`src/Kouki.Kuroishi/Commands/TaskCommands.cs`).
  - Напоминания: `add_reminder`, `list_reminders`, `cancel_reminder`, `complete_reminder`, `snooze_reminder`, `take_due_reminders` + MCP-обёртки `mcp_add_reminder`, `mcp_list_reminders`, `mcp_complete_reminder`.
  - Вопросы: `list_questions`, `question_to_task`, `dismiss_question`.
- **MCP-инструменты:** `kouki_list_tasks`, `kouki_complete_task`, `kouki_add_reminder`, `kouki_list_reminders`, `kouki_complete_reminder`.
- **HTTP-эндпоинты:** `/api/tasks*`, `/api/reminders*`, `GET /api/questions`, `POST /api/questions/{id:guid}/task`.
- **Хуки:** `kuroishi.tasks.summary`, `kuroishi.tasks.board`, `kuroishi.tasks.recent`, `kuroishi.tasks.vikunja`, `kuroishi.reminders.due`, `kuroishi.questions.pending`.
- **Фабрика задач:** `TaskFactory` / `TaskFactoryAdapter` (`ITaskFactory`).

## Сборка и тесты

```bash
cd modules/kouki-module-kuroishi
dotnet test kouki-module-kuroishi.slnx --artifacts-path ../../_scratch/art-kuroishi -m:1 -nodeReuse:false
```

Подробная документация — в банке знаний [`kouki-knowledge/docs/modules/kuroishi.md`](../../kouki-knowledge/docs/modules/kuroishi.md).
