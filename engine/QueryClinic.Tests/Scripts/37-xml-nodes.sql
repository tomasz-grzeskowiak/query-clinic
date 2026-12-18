SELECT t.c.value('(./@id)[1]', 'int') AS Id FROM @x.nodes('/r/i') AS t(c);
