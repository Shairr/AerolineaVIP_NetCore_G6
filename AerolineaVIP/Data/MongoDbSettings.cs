//********************************************
// Configuración de conexión a MongoDB (AerolineaVIP_MongoBD)
//********************************************
namespace AerolineaVIP.Data
{
    public class MongoDbSettings
    {
        public string ConnectionString { get; set; } = string.Empty;
        public string DatabaseName { get; set; } = string.Empty;
    }
}
//********************************************
