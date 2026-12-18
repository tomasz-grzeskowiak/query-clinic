SELECT j.id, j.name FROM OPENJSON(@json, '$.items') WITH (id int '$.id', name nvarchar(50) '$.name') AS j;
