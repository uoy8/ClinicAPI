using ClinicAPI.DTOs;
using ClinicAPI.Services;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAPI.Controllers;

[ApiController]
[Route("api/appointments")]
public class AppointmentsController : ControllerBase
{
    private readonly AppointmentService _service;

    public AppointmentsController(AppointmentService service)
        => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? status,
        [FromQuery] string? patientLastName)
    {
        var list = await _service.GetAllAsync(status, patientLastName);
        return Ok(list);
    }

    [HttpGet("{idAppointment:int}")]
    public async Task<IActionResult> GetById(int idAppointment)
    {
        var dto = await _service.GetByIdAsync(idAppointment);
        if (dto is null)
            return NotFound(new ErrorResponseDto { Message = $"Appointment {idAppointment} not found." });
        return Ok(dto);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateAppointmentRequestDto dto)
    {
        try
        {
            var newId = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { idAppointment = newId }, new { idAppointment = newId });
        }
        catch (ServiceException ex)
        {
            return StatusCode(ex.StatusCode, new ErrorResponseDto { Message = ex.Message });
        }
    }

    [HttpPut("{idAppointment:int}")]
    public async Task<IActionResult> Update(int idAppointment, [FromBody] UpdateAppointmentRequestDto dto)
    {
        try
        {
            await _service.UpdateAsync(idAppointment, dto);
            return Ok();
        }
        catch (ServiceException ex)
        {
            return StatusCode(ex.StatusCode, new ErrorResponseDto { Message = ex.Message });
        }
    }

    [HttpDelete("{idAppointment:int}")]
    public async Task<IActionResult> Delete(int idAppointment)
    {
        try
        {
            await _service.DeleteAsync(idAppointment);
            return NoContent();
        }
        catch (ServiceException ex)
        {
            return StatusCode(ex.StatusCode, new ErrorResponseDto { Message = ex.Message });
        }
    }
}