using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Especialidade
{
    public int Id { get; set; }

    public string Nombre { get; set; } = null!;

    public virtual ICollection<Veterinario> Veterinarios { get; set; } = new List<Veterinario>();
}
