using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class CitaServicio
{
    public int Id { get; set; }

    public int CitaId { get; set; }

    public int ServicioId { get; set; }

    public int? Cantidad { get; set; }

    public decimal PrecioAplicado { get; set; }

    public virtual Cita Cita { get; set; } = null!;

    public virtual Servicio Servicio { get; set; } = null!;
}
