IF @@ROWCOUNT = 0 RAISERROR (N'No rows for %d', 16, 1, @id) WITH NOWAIT;
