using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Mascota
{
    public int Id { get; set; }

    public int DuenoId { get; set; }

    public int RazaId { get; set; }

    public string Nombre { get; set; } = null!;

    public DateOnly? FechaNacimiento { get; set; }

    public string? Sexo { get; set; }

    public decimal? PesoKg { get; set; }

    public virtual ICollection<Cita> Cita { get; set; } = new List<Cita>();

    public virtual Dueno Dueno { get; set; } = null!;

    public virtual Raza Raza { get; set; } = null!;
}
