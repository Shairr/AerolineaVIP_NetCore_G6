//********************************************
// Clase parcial, lógica de negocio y Metadata: Pasajero
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(PasajeroMetadata))]
    public partial class Pasajero
    {
        // Campo de formulario para elegir tipoDocumento (no se guarda en MongoDB)
        [BsonIgnore]
        public string? tipoDocumentoCodigo { get; set; }

        [BsonIgnore, ValidateNever]
        public string NombreCompleto => $"{nombres} {apellidos}".Trim();

        [BsonIgnore, ValidateNever]
        public string DocumentoTexto => tipoDocumento != null
            ? $"{tipoDocumento.codigo}: {numeroDocumento}"
            : numeroDocumento;

        [BsonIgnore, ValidateNever]
        public string FechaNacimientoTexto => fechaNacimiento.HasValue
            ? fechaNacimiento.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : "No registrada";

        [BsonIgnore, ValidateNever]
        public string FechaRegistroTexto => fechaRegistro.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        // Regla de negocio: normalización y validación de documento ecuatoriano / pasaporte
        public string? ValidarReglasNegocio()
        {
            string tipo = (tipoDocumentoCodigo ?? tipoDocumento?.codigo ?? "CEDULA").Trim().ToUpperInvariant();
            numeroDocumento = ValidadorEcuador.NormalizarDocumento(numeroDocumento);
            nombres = ValidadorEcuador.NormalizarNombrePropio(nombres);
            apellidos = ValidadorEcuador.NormalizarNombrePropio(apellidos);

            if (!ValidadorEcuador.ValidarNombreApellido(nombres, 60))
                return "Los nombres deben contener únicamente letras (entre 2 y 60 caracteres).";

            if (!ValidadorEcuador.ValidarNombreApellido(apellidos, 60))
                return "Los apellidos deben contener únicamente letras (entre 2 y 60 caracteres).";

            if (tipo == "CEDULA" && !ValidadorEcuador.ValidarCedula(numeroDocumento))
                return "La cédula ecuatoriana ingresada no es válida. Verifique los dígitos e intente nuevamente.";

            if (tipo == "PASAPORTE" && !ValidadorEcuador.ValidarPasaporte(numeroDocumento))
                return "El pasaporte debe tener entre 6 y 15 caracteres alfanuméricos.";

            if (!string.IsNullOrWhiteSpace(correo))
            {
                correo = ValidadorEcuador.NormalizarEmail(correo);
                if (!ValidadorEcuador.ValidarEmail(correo))
                    return "El formato del correo electrónico no es válido.";
            }

            if (!string.IsNullOrWhiteSpace(telefono))
            {
                telefono = ValidadorEcuador.NormalizarTelefono(telefono);
                if (!ValidadorEcuador.ValidarTelefonoEcuador(telefono))
                    return "El teléfono debe ser un número celular ecuatoriano válido (09xxxxxxxx).";
            }

            if (fechaNacimiento.HasValue)
            {
                if (!ValidadorEcuador.ValidarFechaNacimiento(fechaNacimiento, out var errorFecha, out _))
                    return errorFecha;
            }

            return null;
        }

        //********************************************
        // Lógica de negocio de lista de pasajeros y sesión SIN serialización JSON (Reglas 6 y 7)
        private const string SessionPaxCountKey = "Reserva_PaxCount";

        public static List<string> ValidarListaPasajerosSinDuplicados(IList<Pasajero>? pasajeros, IList<string> asientos)
        {
            var errores = new List<string>();
            if (pasajeros == null || pasajeros.Count != asientos.Count)
            {
                errores.Add("Debe completar los datos de todos los pasajeros seleccionados.");
                return errores;
            }

            var documentosUnicos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pasajeros.Count; i++)
            {
                var p = pasajeros[i];
                var error = p.ValidarReglasNegocio();
                if (error != null)
                {
                    errores.Add($"Pasajero {i + 1} (Asiento {asientos[i]}): {error}");
                    continue;
                }

                var tipoCod = (p.tipoDocumentoCodigo ?? p.tipoDocumento?.codigo ?? "CEDULA").Trim().ToUpperInvariant();
                var claveDoc = $"{tipoCod}:{p.numeroDocumento}";
                if (!documentosUnicos.Add(claveDoc))
                {
                    errores.Add($"El documento {p.numeroDocumento} se encuentra duplicado en esta reserva.");
                }
            }

            return errores;
        }

        public Pasajero ConstruirEntidadParaInsercion(int idSqlNuevo, string descripcionTipoDocumento, DateTime ahoraUtc)
        {
            string tipoCod = (tipoDocumentoCodigo ?? tipoDocumento?.codigo ?? "CEDULA").Trim().ToUpperInvariant();
            return new Pasajero
            {
                _id = ObjectId.GenerateNewId().ToString(),
                idSql = idSqlNuevo,
                tipoDocumento = new TipoDocumentoEmb { codigo = tipoCod, descripcion = descripcionTipoDocumento },
                numeroDocumento = ValidadorEcuador.NormalizarDocumento(numeroDocumento),
                nombres = ValidadorEcuador.NormalizarNombrePropio(nombres),
                apellidos = ValidadorEcuador.NormalizarNombrePropio(apellidos),
                fechaNacimiento = fechaNacimiento.HasValue ? DateTime.SpecifyKind(fechaNacimiento.Value.Date, DateTimeKind.Utc) : null,
                correo = string.IsNullOrWhiteSpace(correo) ? null : ValidadorEcuador.NormalizarEmail(correo),
                telefono = string.IsNullOrWhiteSpace(telefono) ? null : ValidadorEcuador.NormalizarTelefono(telefono),
                fechaRegistro = ahoraUtc
            };
        }

        // Almacena temporalmente los pasajeros del embudo de reserva en ISession usando claves planas (0 JSON)
        public static void GuardarEnSesion(ISession session, IList<Pasajero> pasajeros)
        {
            LimpiarSesion(session);
            session.SetInt32(SessionPaxCountKey, pasajeros.Count);
            for (int i = 0; i < pasajeros.Count; i++)
            {
                var p = pasajeros[i];
                session.SetString($"Reserva_Pax_{i}_TipoDoc", p.tipoDocumentoCodigo ?? p.tipoDocumento?.codigo ?? "CEDULA");
                session.SetString($"Reserva_Pax_{i}_NumDoc", p.numeroDocumento ?? string.Empty);
                session.SetString($"Reserva_Pax_{i}_Nombres", p.nombres ?? string.Empty);
                session.SetString($"Reserva_Pax_{i}_Apellidos", p.apellidos ?? string.Empty);
                session.SetString($"Reserva_Pax_{i}_FechaNac", p.fechaNacimiento.HasValue ? p.fechaNacimiento.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
                session.SetString($"Reserva_Pax_{i}_Correo", p.correo ?? string.Empty);
                session.SetString($"Reserva_Pax_{i}_Telefono", p.telefono ?? string.Empty);
            }
        }

        public static List<Pasajero> LeerDeSesion(ISession session)
        {
            var lista = new List<Pasajero>();
            int? count = session.GetInt32(SessionPaxCountKey);
            if (!count.HasValue || count.Value <= 0) return lista;

            for (int i = 0; i < count.Value; i++)
            {
                var fechaStr = session.GetString($"Reserva_Pax_{i}_FechaNac");
                DateTime? fechaNac = DateTime.TryParseExact(fechaStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed
                    : null;

                lista.Add(new Pasajero
                {
                    tipoDocumentoCodigo = session.GetString($"Reserva_Pax_{i}_TipoDoc") ?? "CEDULA",
                    numeroDocumento = session.GetString($"Reserva_Pax_{i}_NumDoc") ?? string.Empty,
                    nombres = session.GetString($"Reserva_Pax_{i}_Nombres") ?? string.Empty,
                    apellidos = session.GetString($"Reserva_Pax_{i}_Apellidos") ?? string.Empty,
                    fechaNacimiento = fechaNac,
                    correo = session.GetString($"Reserva_Pax_{i}_Correo"),
                    telefono = session.GetString($"Reserva_Pax_{i}_Telefono")
                });
            }

            return lista;
        }

        public static void LimpiarSesion(ISession session)
        {
            int count = session.GetInt32(SessionPaxCountKey) ?? 0;
            for (int i = 0; i < Math.Max(count, 7); i++)
            {
                session.Remove($"Reserva_Pax_{i}_TipoDoc");
                session.Remove($"Reserva_Pax_{i}_NumDoc");
                session.Remove($"Reserva_Pax_{i}_Nombres");
                session.Remove($"Reserva_Pax_{i}_Apellidos");
                session.Remove($"Reserva_Pax_{i}_FechaNac");
                session.Remove($"Reserva_Pax_{i}_Correo");
                session.Remove($"Reserva_Pax_{i}_Telefono");
            }
            session.Remove(SessionPaxCountKey);
        }
        //********************************************
    }

    public class PasajeroMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [ValidateNever]
        public TipoDocumentoEmb tipoDocumento { get; set; } = default!;

        [Display(Name = "Tipo de documento")]
        [Required(ErrorMessage = "Seleccione el tipo de documento.")]
        public string? tipoDocumentoCodigo { get; set; }

        [Display(Name = "Número de documento")]
        [Required(ErrorMessage = "El número de documento es obligatorio.")]
        [StringLength(20, MinimumLength = 5, ErrorMessage = "El documento debe tener entre 5 y 20 caracteres.")]
        public string numeroDocumento { get; set; } = default!;

        [Display(Name = "Nombres")]
        [Required(ErrorMessage = "Los nombres son obligatorios.")]
        [StringLength(60, MinimumLength = 2)]
        public string nombres { get; set; } = default!;

        [Display(Name = "Apellidos")]
        [Required(ErrorMessage = "Los apellidos son obligatorios.")]
        [StringLength(60, MinimumLength = 2)]
        public string apellidos { get; set; } = default!;

        [Display(Name = "Fecha de nacimiento")]
        [DataType(DataType.Date)]
        public DateTime? fechaNacimiento { get; set; }

        [Display(Name = "Correo electrónico")]
        [EmailAddress(ErrorMessage = "Ingrese un correo electrónico válido.")]
        [StringLength(100)]
        public string? correo { get; set; }

        [Display(Name = "Teléfono celular")]
        [StringLength(20)]
        public string? telefono { get; set; }

        [Display(Name = "Fecha de registro")]
        [ValidateNever]
        public DateTime fechaRegistro { get; set; }
    }
}
//********************************************
