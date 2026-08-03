using ApiFacturas.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ApiFacturas.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class WorkerController : ControllerBase
{
    [HttpGet("status")]
    public IActionResult GetStatus()
    {
        return Ok(new
        {
            Running = GmailTriggerService.IsEnabled,
            LastRun = GmailTriggerService.LastRunTime,
            LastStatus = GmailTriggerService.LastRunStatus,
            TotalProcessed = GmailTriggerService.TotalProcessed
        });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("start")]
    public IActionResult Start()
    {
        GmailTriggerService.IsEnabled = true;
        return Ok(new { Running = true, Message = "Worker iniciado" });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("stop")]
    public IActionResult Stop()
    {
        GmailTriggerService.IsEnabled = false;
        return Ok(new { Running = false, Message = "Worker detenido" });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("scan-historic")]
    public async Task<IActionResult> ScanHistoric([FromBody] HistoricScanDto dto, [FromServices] GmailTriggerService worker)
    {
        // Esto correrá en background para no bloquear el request de HTTP si demora 10 mins
        _ = Task.Run(async () => {
            try { await worker.RunHistoricScanAsync(dto.Desde, dto.Hasta); } catch { }
        });
        
        return Ok(new { Message = "Escáner histórico iniciado en segundo plano" });
    }
}

public class HistoricScanDto
{
    public DateTime Desde { get; set; }
    public DateTime Hasta { get; set; }
}
