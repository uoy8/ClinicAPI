using System.Data;
using ClinicAPI.DTOs;
using Microsoft.Data.SqlClient;

namespace ClinicAPI.Services;

public class AppointmentService
{
    private readonly string _connectionString;

    public AppointmentService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
                            ?? throw new InvalidOperationException("Connection string not found.");
    }


    public async Task<List<AppointmentListDto>> GetAllAsync(string? status, string? patientLastName)
    {
        var results = new List<AppointmentListDto>();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand("""
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            WHERE (@Status IS NULL OR a.Status = @Status)
              AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
            ORDER BY a.AppointmentDate;
            """, connection);

        command.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value =
            (object?)status ?? DBNull.Value;
        command.Parameters.Add("@PatientLastName", SqlDbType.NVarChar, 80).Value =
            (object?)patientLastName ?? DBNull.Value;

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new AppointmentListDto
            {
                IdAppointment  = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status         = reader.GetString(reader.GetOrdinal("Status")),
                Reason         = reader.GetString(reader.GetOrdinal("Reason")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail   = reader.GetString(reader.GetOrdinal("PatientEmail"))
            });
        }

        return results;
    }


    public async Task<AppointmentDetailsDto?> GetByIdAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand("""
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                a.InternalNotes,
                a.CreatedAt,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email                          AS PatientEmail,
                p.PhoneNumber                    AS PatientPhoneNumber,
                d.FirstName + N' ' + d.LastName  AS DoctorFullName,
                d.LicenseNumber                  AS DoctorLicenseNumber,
                s.Name                           AS Specialization
            FROM dbo.Appointments a
            JOIN dbo.Patients        p ON p.IdPatient        = a.IdPatient
            JOIN dbo.Doctors         d ON d.IdDoctor         = a.IdDoctor
            JOIN dbo.Specializations s ON s.IdSpecialization = d.IdSpecialization
            WHERE a.IdAppointment = @IdAppointment;
            """, connection);

        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        return new AppointmentDetailsDto
        {
            IdAppointment      = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
            AppointmentDate    = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
            Status             = reader.GetString(reader.GetOrdinal("Status")),
            Reason             = reader.GetString(reader.GetOrdinal("Reason")),
            InternalNotes      = reader.IsDBNull(reader.GetOrdinal("InternalNotes"))
                                     ? null
                                     : reader.GetString(reader.GetOrdinal("InternalNotes")),
            CreatedAt          = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
            PatientFullName    = reader.GetString(reader.GetOrdinal("PatientFullName")),
            PatientEmail       = reader.GetString(reader.GetOrdinal("PatientEmail")),
            PatientPhoneNumber = reader.GetString(reader.GetOrdinal("PatientPhoneNumber")),
            DoctorFullName     = reader.GetString(reader.GetOrdinal("DoctorFullName")),
            DoctorLicenseNumber = reader.GetString(reader.GetOrdinal("DoctorLicenseNumber")),
            Specialization     = reader.GetString(reader.GetOrdinal("Specialization"))
        };
    }


    /// <summary>
    /// Returns the new IdAppointment, or throws ServiceException on business-rule violations.
    /// </summary>
    public async Task<int> CreateAsync(CreateAppointmentRequestDto dto)
    {
        // Basic input validation
        if (dto.AppointmentDate <= DateTime.UtcNow)
            throw new ServiceException(400, "Appointment date cannot be in the past.");

        if (string.IsNullOrWhiteSpace(dto.Reason))
            throw new ServiceException(400, "Reason cannot be empty.");

        if (dto.Reason.Length > 250)
            throw new ServiceException(400, "Reason cannot exceed 250 characters.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using (var cmd = new SqlCommand(
            "SELECT COUNT(1) FROM dbo.Patients WHERE IdPatient = @Id AND IsActive = 1;",
            connection))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = dto.IdPatient;
            var count = (int)(await cmd.ExecuteScalarAsync())!;
            if (count == 0)
                throw new ServiceException(400, $"Patient {dto.IdPatient} does not exist or is not active.");
        }

        await using (var cmd = new SqlCommand(
            "SELECT COUNT(1) FROM dbo.Doctors WHERE IdDoctor = @Id AND IsActive = 1;",
            connection))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = dto.IdDoctor;
            var count = (int)(await cmd.ExecuteScalarAsync())!;
            if (count == 0)
                throw new ServiceException(400, $"Doctor {dto.IdDoctor} does not exist or is not active.");
        }

        await using (var cmd = new SqlCommand("""
            SELECT COUNT(1)
            FROM dbo.Appointments
            WHERE IdDoctor        = @IdDoctor
              AND AppointmentDate = @AppointmentDate
              AND Status          = N'Scheduled';
            """, connection))
        {
            cmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
            cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
            var count = (int)(await cmd.ExecuteScalarAsync())!;
            if (count > 0)
                throw new ServiceException(409, "The doctor already has a scheduled appointment at that time.");
        }

        await using var insertCmd = new SqlCommand("""
            INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason)
            OUTPUT INSERTED.IdAppointment
            VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason);
            """, connection);

        insertCmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
        insertCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
        insertCmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
        insertCmd.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = dto.Reason;

        var newId = (int)(await insertCmd.ExecuteScalarAsync())!;
        return newId;
    }


    public async Task UpdateAsync(int idAppointment, UpdateAppointmentRequestDto dto)
    {
        var validStatuses = new[] { "Scheduled", "Completed", "Cancelled" };
        if (!validStatuses.Contains(dto.Status))
            throw new ServiceException(400, $"Status must be one of: {string.Join(", ", validStatuses)}.");

        if (string.IsNullOrWhiteSpace(dto.Reason))
            throw new ServiceException(400, "Reason cannot be empty.");

        if (dto.Reason.Length > 250)
            throw new ServiceException(400, "Reason cannot exceed 250 characters.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        string currentStatus;
        DateTime currentDate;
        await using (var cmd = new SqlCommand(
            "SELECT Status, AppointmentDate FROM dbo.Appointments WHERE IdAppointment = @Id;",
            connection))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = idAppointment;
            await using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                throw new ServiceException(404, $"Appointment {idAppointment} not found.");
            currentStatus = reader.GetString(0);
            currentDate   = reader.GetDateTime(1);
        }

        if (currentStatus == "Completed" && dto.AppointmentDate != currentDate)
            throw new ServiceException(409, "Cannot change the date of a completed appointment.");

        await using (var cmd = new SqlCommand(
            "SELECT COUNT(1) FROM dbo.Patients WHERE IdPatient = @Id AND IsActive = 1;",
            connection))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = dto.IdPatient;
            var count = (int)(await cmd.ExecuteScalarAsync())!;
            if (count == 0)
                throw new ServiceException(400, $"Patient {dto.IdPatient} does not exist or is not active.");
        }

        await using (var cmd = new SqlCommand(
            "SELECT COUNT(1) FROM dbo.Doctors WHERE IdDoctor = @Id AND IsActive = 1;",
            connection))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = dto.IdDoctor;
            var count = (int)(await cmd.ExecuteScalarAsync())!;
            if (count == 0)
                throw new ServiceException(400, $"Doctor {dto.IdDoctor} does not exist or is not active.");
        }

        if (dto.AppointmentDate != currentDate)
        {
            await using var cmd = new SqlCommand("""
                SELECT COUNT(1)
                FROM dbo.Appointments
                WHERE IdDoctor        = @IdDoctor
                  AND AppointmentDate = @AppointmentDate
                  AND Status          = N'Scheduled'
                  AND IdAppointment  <> @IdAppointment;
                """, connection);
            cmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
            cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
            cmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
            var count = (int)(await cmd.ExecuteScalarAsync())!;
            if (count > 0)
                throw new ServiceException(409, "The doctor already has a scheduled appointment at that time.");
        }

        await using var updateCmd = new SqlCommand("""
            UPDATE dbo.Appointments
            SET IdPatient       = @IdPatient,
                IdDoctor        = @IdDoctor,
                AppointmentDate = @AppointmentDate,
                Status          = @Status,
                Reason          = @Reason,
                InternalNotes   = @InternalNotes
            WHERE IdAppointment = @IdAppointment;
            """, connection);

        updateCmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
        updateCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
        updateCmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
        updateCmd.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value = dto.Status;
        updateCmd.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = dto.Reason;
        updateCmd.Parameters.Add("@InternalNotes", SqlDbType.NVarChar, 500).Value =
            (object?)dto.InternalNotes ?? DBNull.Value;
        updateCmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await updateCmd.ExecuteNonQueryAsync();
    }


    public async Task DeleteAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        string status;
        await using (var cmd = new SqlCommand(
            "SELECT Status FROM dbo.Appointments WHERE IdAppointment = @Id;",
            connection))
        {
            cmd.Parameters.Add("@Id", SqlDbType.Int).Value = idAppointment;
            var result = await cmd.ExecuteScalarAsync();
            if (result is null)
                throw new ServiceException(404, $"Appointment {idAppointment} not found.");
            status = (string)result;
        }

        if (status == "Completed")
            throw new ServiceException(409, "Cannot delete a completed appointment.");

        await using var deleteCmd = new SqlCommand(
            "DELETE FROM dbo.Appointments WHERE IdAppointment = @Id;",
            connection);
        deleteCmd.Parameters.Add("@Id", SqlDbType.Int).Value = idAppointment;
        await deleteCmd.ExecuteNonQueryAsync();
    }
}


public class ServiceException : Exception
{
    public int StatusCode { get; }
    public ServiceException(int statusCode, string message) : base(message)
        => StatusCode = statusCode;
}