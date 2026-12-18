using System.Reflection.Metadata.Ecma335;
using Npgsql;
using NpgsqlTypes;
using UserManagementApi.Models;

namespace UserManagementApi.Repositories;

public class PostgresUserRepository : IUserRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresUserRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<bool> EmailExistsAsync(string email, CancellationToken ct = default)
    {
        string sql = "SELECT COUNT(1)FROM app_users WHERE LOWER(email) = LOWER(@email);";

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@email", email);

        var count = (long)(await cmd.ExecuteScalarAsync()?? 0L);
        return count > 0;
    }

    public async Task<bool> EmailExistsForOtherUserAsync(string email, Guid exludeUserId, CancellationToken ct = default)
    {
        string sql = """
        SELECT COUNT(1)
        FROM app_users
        WHERE LOWER(email) = LOWER(@email) AND id <> @id;
        """;
        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@id", exludeUserId);

        var count = (long)(await cmd.ExecuteScalarAsync() ?? 0L);
        return count > 0;
    }

    public async Task<bool> UpdateAsync(User user, CancellationToken ct = default)
    {
        string sql = """
        UPDATE app_users
        SET username = @username,
            email = @email,
            age = @age
        WHERE id = @id;
        """;

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@id",user.Id);
        cmd.Parameters.AddWithValue("@username", user.Username);
        cmd.Parameters.AddWithValue("@email",user.Email);
        cmd.Parameters.AddWithValue("@age",user.Age);

        try{
        int rowsAffected = await cmd.ExecuteNonQueryAsync();
        return rowsAffected > 0;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return false;
        }
    }    

    public async Task<bool> AddAsync(User user, CancellationToken ct = default)
    {
        string sql= """
        INSERT INTO app_users (id, username, email, age, created_at, password_hash)
        VALUES (@id, @username, @email, @age, @created_at, @password_hash);
        """;

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@id", user.Id);
        cmd.Parameters.AddWithValue("@username", user.Username);
        cmd.Parameters.AddWithValue("@email", user.Email);
        cmd.Parameters.AddWithValue("@age", user.Age);
        cmd.Parameters.AddWithValue("@created_at", user.CreatedAt);
        cmd.Parameters.AddWithValue("@password_hash", user.PasswordHash);

        try{
            await cmd.ExecuteNonQueryAsync();
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return false;
        }
    }

    public async Task<User?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        string sql = """
        SELECT id, username, email, age, created_at, password_hash
        FROM app_users
        WHERE id = @id;
        """;

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@id", id);

        await using var reader = await cmd.ExecuteReaderAsync();

        if(!await reader.ReadAsync())
        {
            return null;
        }

        return new User(
            reader.GetGuid(0),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetString(5)
        );
    }

    public async Task<User?> GetByEmailAsync(string email, CancellationToken ct = default)
    {
        string sql = """
        SELECT id, username, email, age, created_at, password_hash,role
        FROM app_users
        WHERE LOWER(email) = LOWER(@email)
        LIMIT 1;
        """;

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@email", email);

        await using var reader = await cmd.ExecuteReaderAsync();

        if(!await reader.ReadAsync())
        {
            return null;
        }

        return new User(
            reader.GetGuid(0),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetString(5),
            reader.GetString(6)
        );
    }
    public async Task<(IReadOnlyList<User> Items, long TotalCount)> GetAllAsync(int page, int pageSize, string? search, CancellationToken ct = default)
    {
        int offset = (page - 1) * pageSize;
        string? searchPattern = string.IsNullOrWhiteSpace(search) ? null : $"%{search.ToLower()}%";

        //1. Count total items matching the search criteria
        string countSql = """
        SELECT COUNT(1)
        FROM app_users
        WHERE (@search:: text IS NULL OR LOWER(username) LIKE @search::text OR LOWER(email) LIKE @search::text);
        """;

        await using var countCmd = _dataSource.CreateCommand(countSql);
        countCmd.Parameters.AddWithValue("@search", searchPattern ?? (object)DBNull.Value);
        long totalCount = (long)(await countCmd.ExecuteScalarAsync() ?? 0L);

        //2. Fetch paginated items matching the search criteria
        string dataSql = """
        SELECT id, username, email, age, created_at, password_hash
        FROM app_users
        WHERE (@search::text IS NULL OR LOWER(username) LIKE @search::text OR LOWER(email) LIKE @search::text)
        ORDER BY created_at DESC
        LIMIT @pageSize OFFSET @offset;
        """;

        await using var cmd = _dataSource.CreateCommand(dataSql);
        cmd.Parameters.Add(new NpgsqlParameter<string?>("@search", searchPattern));
        cmd.Parameters.AddWithValue("@pageSize", pageSize);
        cmd.Parameters.AddWithValue("@offset", offset);

        var users = new List<User>();
        await using var reader = await cmd.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            var user = new User(
                reader.GetGuid(0),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(5) 
            );

            users.Add(user);
        }

        return (users, totalCount);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        string sql = "DELETE FROM app_users WHERE id = @id;";

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("@id", id);

        int rowsAffected = await cmd.ExecuteNonQueryAsync();
        //Returns true if a row was found and removed, false otherwise
        return rowsAffected > 0;
    }

}