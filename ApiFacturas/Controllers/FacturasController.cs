using Facturas.Core.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ApiFacturas.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FacturasController : ControllerBase
{
    private readonly SqlServerDbContext _context;

    public FacturasController(SqlServerDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetFacturas([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var total = await _context.Facturas.CountAsync();
        var data = await _context.Facturas
            .OrderByDescending(f => f.FechaFac)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new { Total = total, Data = data, Page = page, PageSize = pageSize });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetFacturaById(int id)
    {
        var factura = await _context.Facturas
            .FirstOrDefaultAsync(f => f.Id == id);

        if (factura == null) return NotFound();

        return Ok(factura);
    }
}
