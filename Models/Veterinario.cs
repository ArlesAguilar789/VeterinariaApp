using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Veterinario
{
    public int Id { get; set; }

    public string Nombre { get; set; } = null!;

    public string Apellido { get; set; } = null!;

    public string? Cedula { get; set; }

    public string? Telefono { get; set; }

    public virtual ICollection<Cita> Cita { get; set; } = new List<Cita>();

    public virtual ICollection<Usuario> Usuarios { get; set; } = new List<Usuario>();

    public virtual ICollection<Especialidade> Especialidads { get; set; } = new List<Especialidade>();
}
