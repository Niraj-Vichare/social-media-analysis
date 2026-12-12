using Enterprise.DbMigrator;

// Exit codes: 0 = up to date / applied, 1 = a migration failed, 2 = configuration or input error,
// 3 = database unreachable. Compose dependants use `service_completed_successfully`.
return await MigratorApp.RunAsync(args, CancellationToken.None);
