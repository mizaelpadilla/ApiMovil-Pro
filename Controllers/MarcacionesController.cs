using ApiMovil.Data;
using ApiMovil.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ApiMovil.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class MarcacionesController : ControllerBase
    {
        private readonly AppDbContext _context;

        public MarcacionesController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> GetMarcaciones([FromQuery] int limit = 100)
        {
            try
            {
                var marcacionesRaw = await _context.Marcaciones
                    .Include(m => m.Empleado)
                    .Where(m => m.Estado == true)
                    .AsNoTracking()
                    .OrderByDescending(m => m.Fecha)
                    .ToListAsync();

                // Agrupamos por Empleado y Fecha para mostrar "Una sola línea" por día consolidada
                var agrupado = marcacionesRaw
                    .GroupBy(m => new { m.IdEmpleado, FechaStr = m.Fecha.ToString("yyyy-MM-dd") })
                    .Select(g => new {
                        IdMarcacion = g.First().IdMarcacion,
                        IdEmpleado = g.Key.IdEmpleado,
                        Fecha = g.Key.FechaStr,
                        // Consolidamos los tiempos: tomamos la primera entrada y la última salida del día
                        HoraEntrada = g.Where(x => x.HoraEntrada.HasValue).OrderBy(x => x.HoraEntrada).Select(x => x.HoraEntrada.ToString()).FirstOrDefault(),
                        InicioDescanso = g.Where(x => x.InicioDescanso.HasValue).OrderBy(x => x.InicioDescanso).Select(x => x.InicioDescanso.ToString()).FirstOrDefault(),
                        FinDescanso = g.Where(x => x.FinDescanso.HasValue).OrderBy(x => x.FinDescanso).Select(x => x.FinDescanso.ToString()).FirstOrDefault(),
                        HoraSalida = g.Where(x => x.HoraSalida.HasValue).OrderByDescending(x => x.HoraSalida).Select(x => x.HoraSalida.ToString()).FirstOrDefault(),
                        Latitud = g.FirstOrDefault(x => x.Latitud != null)?.Latitud,
                        Longitud = g.FirstOrDefault(x => x.Longitud != null)?.Longitud,
                        Foto = g.FirstOrDefault(x => !string.IsNullOrEmpty(x.Foto))?.Foto,
                        Empleado = g.First().Empleado == null ? null : new {
                            g.First().Empleado.IdEmpleado,
                            g.First().Empleado.Nombres,
                            g.First().Empleado.Apellidos,
                            g.First().Empleado.DNI
                        },
                        Estado = true
                    })
                    .OrderByDescending(x => x.Fecha)
                    .Take(limit)
                    .ToList();

                return Ok(agrupado);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error al obtener las marcaciones: {ex.Message}");
            }
        }

        [HttpPost]
        public async Task<IActionResult> PostMarcacion([FromBody] Marcacion marcacion)
        {
            if (marcacion == null)
            {
                return BadRequest("Datos de marcación inválidos.");
            }

            try
            {
                var zonaLima = GetZonaHorariaLima();
                var ahoraLima = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zonaLima).DateTime;
                var fechaRecibida = marcacion.Fecha == default ? ahoraLima : marcacion.Fecha;

                marcacion.Fecha = fechaRecibida.Date;

                if (marcacion.Tipo.HasValue)
                {
                    var horaMarcacion = fechaRecibida.TimeOfDay == TimeSpan.Zero ? ahoraLima.TimeOfDay : fechaRecibida.TimeOfDay;

                    if (marcacion.Tipo == 1) marcacion.HoraEntrada = horaMarcacion;
                    else if (marcacion.Tipo == 2) marcacion.InicioDescanso = horaMarcacion;
                    else if (marcacion.Tipo == 3) marcacion.FinDescanso = horaMarcacion;
                    else if (marcacion.Tipo == 4) marcacion.HoraSalida = horaMarcacion;
                }

                marcacion.Estado = true; // Aseguramos que sea visible
                _context.Marcaciones.Add(marcacion);
                await _context.SaveChangesAsync();

                return Ok(new { mensaje = "Marcación registrada correctamente como nuevo registro." });
            }
            catch (Exception ex)
            {
                var errorInterno = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return StatusCode(500, $"Error en SQL Server: {errorInterno}");
            }
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> PutMarcacion(int id, [FromBody] Marcacion marcacion)
        {
            if (id != marcacion.IdMarcacion) return BadRequest();

            _context.Entry(marcacion).State = EntityState.Modified;
            await _context.SaveChangesAsync();

            return Ok(new { mensaje = "Marcación actualizada correctamente" });
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteMarcacion(int id)
        {
            var marcacion = await _context.Marcaciones.FindAsync(id);
            if (marcacion == null) return NotFound();

            marcacion.Estado = false;
            await _context.SaveChangesAsync();

            return Ok(new { mensaje = "Marcación desactivada correctamente" });
        }

        [HttpGet("Reporte")]
        public async Task<IActionResult> GetReporte()
        {
            var marcaciones = await _context.Marcaciones
                .Include(m => m.Empleado)
                .Where(m => m.Estado == true)
                .AsNoTracking()
                .ToListAsync();

            var reporte = marcaciones.Select(m => new {
                IdEmpleado = m.IdEmpleado,
                Trabajador = m.Empleado != null ? $"{m.Empleado.Nombres} {m.Empleado.Apellidos}" : "N/A",
                Fecha = m.Fecha.ToString("yyyy-MM-dd"),
                DiaSemana = m.Fecha.ToString("dddd"),
                HoraEntrada = m.HoraEntrada?.ToString(@"hh\:mm") ?? "--",
                HoraSalida = m.HoraSalida?.ToString(@"hh\:mm") ?? "--"
            });

            return Ok(reporte);
        }

        [HttpPost("Masivo")]
        public async Task<IActionResult> PostMasivo([FromBody] List<Marcacion> marcas)
        {
            foreach (var m in marcas)
            {
                _context.Marcaciones.Add(m);
            }
            await _context.SaveChangesAsync();
            return Ok(new { mensaje = "Marcaciones masivas guardadas" });
        }

        private static TimeZoneInfo GetZonaHorariaLima()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("SA Pacific Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.FindSystemTimeZoneById("America/Lima");
            }
        }
    }
}
