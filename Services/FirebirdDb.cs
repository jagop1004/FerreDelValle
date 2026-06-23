using FirebirdSql.Data.FirebirdClient;

namespace WebApiFerreDelValle.Services{
    public class FirebirdDb{
        private readonly string _connectionString;
        public FirebirdDb(string connectionString){
            _connectionString = connectionString;
        }
        //TODO: convertir async
        public List<MicroInventory> GetFullInventory(){
            List<MicroInventory> returnData = new List<MicroInventory>();
            using (var connection = new FbConnection(_connectionString)){
                try{
                    connection.Open();
                    //TODO: ver como manejar el consumo de todos los articulos en la lectura, son demasiados para solo una 
                    //lectura, quiza poner varias rutas, por lo pronto soo se obtienen 100.
                    string inventorySql = """
                        SELECT FIRST 100 DISTINCT
                            A.ARTICULO_ID AS ID_ARTICULO,
                            C.CLAVE_ARTICULO AS CODIGO,
                            A.NOMBRE AS DESCRIPCION,
                            L.NOMBRE AS CATEGORIA,
                            E.SUCURSAL_ID,
                            E.EXISTENCIA AS CANTIDAD,
                            MAX(P.PRECIO) AS PRECIO_VENTA,
                            MAX(I.IMAGEN) AS BINARIO_IMAGEN
                        FROM EXP_EXISTENCIAS E
                        JOIN ARTICULOS A ON E.ARTICULO_ID = A.ARTICULO_ID
                        JOIN CLAVES_ARTICULOS C ON A.ARTICULO_ID = C.ARTICULO_ID
                        JOIN LINEAS_ARTICULOS L ON A.LINEA_ARTICULO_ID = L.LINEA_ARTICULO_ID
                        LEFT JOIN PRECIOS_ARTICULOS P ON A.ARTICULO_ID = P.ARTICULO_ID
                        LEFT JOIN IMAGENES_ARTICULOS I ON A.ARTICULO_ID = I.ARTICULO_ID
                        WHERE E.EXISTENCIA > 0
                          AND A.ESTATUS = 'A'
                        GROUP BY A.ARTICULO_ID, C.CLAVE_ARTICULO, A.NOMBRE, L.NOMBRE, E.SUCURSAL_ID, E.EXISTENCIA
                        ORDER BY L.NOMBRE, A.NOMBRE;
                    """;
                    using(var cmdDir = new FbCommand(inventorySql, connection)){
                        using(var reader = cmdDir.ExecuteReader()){
                            while(reader.Read()){
                                var articulo = new MicroInventory(
                                    productId:   reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                                    productCode: reader.IsDBNull(1) ? "" : reader.GetString(1).Trim(),
                                    description: reader.IsDBNull(2) ? "" : reader.GetString(2).Trim(),
                                    category:    reader.IsDBNull(3) ? "" : reader.GetString(3).Trim(),
                                    sucId:       reader.IsDBNull(4) ? 0 : reader.GetInt32(4),
                                    qty:         reader.IsDBNull(5) ? 0 : Convert.ToInt32(reader.GetValue(5)), 
                                    salePrice:   reader.IsDBNull(6) ? "0" : reader.GetValue(6).ToString(),
                                    image:       reader.IsDBNull(7) ? null : reader.GetValue(7)
                                );
                                Console.WriteLine(articulo.ToString());
                                returnData.Add(articulo);
                            }
                        };
                    }
                }catch(Exception e){
                    Console.WriteLine($"Failed: {e.Message}");
                }
            }
            return returnData;
        }
        //hacerlo para que acepte varios articulos, no solo uno
        public ResponseQuote PostQuote(int clientId, int articleId, int articleQty, double articlePrice){
            ResponseQuote response;
            ArticlePriceData artPriceData = GetArticlePriceData(articleId, articlePrice, articleQty);
            string folioPre = "PO";
            string folio = CalculateCompleteFolio(folioPre);
            int clienteId = clientId;
            int almacenId = 4123;
            int cajeroId = 342045;
            char tipoDocto = 'O';
            int vendedorId = 261252;
            int cajaId = 342046;
            int sucursalId =384;
            //falta calcular
            decimal precioNeto = artPriceData.netPrice;
            decimal impuestos = artPriceData.tax;
            using(FbConnection conn = new FbConnection(_connectionString)){
                conn.Open();
                using(FbTransaction trans = conn.BeginTransaction()){
                    try{
                        long doctoPvId = GetNextId(conn, trans, "ID_DOCTOS");
                        long detId1 = GetNextId(conn, trans, "ID_CATALOGOS");
                        long claveCliente = GetClientData(clientId, conn, trans).claveCliente;

                        string queryCabecera = @"
                                INSERT INTO DOCTOS_PV (
                                    DOCTO_PV_ID, CAJA_ID, TIPO_DOCTO, SUCURSAL_ID, FOLIO, 
                                    FECHA, HORA, CLIENTE_ID, ALMACEN_ID, MONEDA_ID, 
                                    IMPUESTO_INCLUIDO, TIPO_CAMBIO, ESTATUS, APLICADO, 
                                    IMPORTE_NETO, TOTAL_IMPUESTOS, SISTEMA_ORIGEN, ES_FAC_GLOBAL,
                                    CAJERO_ID, CLAVE_CLIENTE, VENDEDOR_ID
                                ) VALUES (
                                    @doctoId, @cajaId, @tipoDocto, @sucursalId, @folio, 
                                    'TODAY', 'NOW', @clienteId, @almacenId, 1, 
                                    'S', 1.0000, 'P', 'S', 
                                    @importeNeto, @totalImpuestos, 'PV', 'N',
                                    @cajeroId, @claveCliente, @vendedorId
                                );";

                        using (FbCommand cmdCab = new FbCommand(queryCabecera, conn, trans))
                        {
                            cmdCab.Parameters.AddWithValue("@doctoId", doctoPvId);
                            cmdCab.Parameters.AddWithValue("@cajaId", cajaId); // ID de tu caja
                            cmdCab.Parameters.AddWithValue("@tipoDocto", tipoDocto);
                            cmdCab.Parameters.AddWithValue("@sucursalId", sucursalId); // ID de tu sucursal
                            cmdCab.Parameters.AddWithValue("@folio", folio);
                            cmdCab.Parameters.AddWithValue("@clienteId", clienteId);
                            cmdCab.Parameters.AddWithValue("@almacenId", almacenId);
                            cmdCab.Parameters.AddWithValue("@importeNeto", precioNeto);
                            cmdCab.Parameters.AddWithValue("@totalImpuestos", impuestos);
                            cmdCab.Parameters.AddWithValue("@cajeroId", cajeroId);
                            cmdCab.Parameters.AddWithValue("@claveCliente", claveCliente);
                            cmdCab.Parameters.AddWithValue("@vendedorId", vendedorId);

                            cmdCab.ExecuteNonQuery();
                        }

                        // 3. INSERTAR PARTIDA 1 (DOCTOS_PV_DET)
                        string queryDetalle = @"
                            INSERT INTO DOCTOS_PV_DET (
                                DOCTO_PV_DET_ID, DOCTO_PV_ID, ARTICULO_ID, UNIDADES, 
                                UNIDADES_DEV, UNIDADES_SURT, UNIDADES_A_SURTIR, 
                                PRECIO_UNITARIO, PRECIO_UNITARIO_IMPTO, PRECIO_TOTAL_NETO, 
                                ROL, POSICION
                            ) VALUES (
                                @detId, @doctoId, @articuloId, @unidades, 
                                0, 0, @unidades, 
                                @precioUnit, @precioUnitImpto, @precioTotal, 
                                'N', @posicion
                            );";

                        using (FbCommand cmdDet = new FbCommand(queryDetalle, conn, trans))
                        {
                            cmdDet.Parameters.AddWithValue("@detId", detId1);
                            cmdDet.Parameters.AddWithValue("@doctoId", doctoPvId); // Amarrado a la cabecera
                            cmdDet.Parameters.AddWithValue("@articuloId", artPriceData.articleId); // ID del artículo en Microsip
                            cmdDet.Parameters.AddWithValue("@unidades", artPriceData.units);
                            cmdDet.Parameters.AddWithValue("@precioUnit", artPriceData.unitPrice);
                            cmdDet.Parameters.AddWithValue("@precioUnitImpto", artPriceData.unitPriceWTax);
                            cmdDet.Parameters.AddWithValue("@precioTotal", artPriceData.netPrice);
                            cmdDet.Parameters.AddWithValue("@posicion", 1);

                            cmdDet.ExecuteNonQuery();
                        }

                        // Si todo se ejecutó correctamente, confirmamos los cambios en la BD
                        trans.Commit();
                        Console.WriteLine($"Pedido {folio} insertado con éxito con el ID: {doctoPvId}");
                        response = new ResponseQuote(folio, Convert.ToString(doctoPvId), true);
                    }catch(Exception e){
                        trans.Rollback();
                        Console.WriteLine(e.Message);
                        response = new ResponseQuote("", "", false);
                    }
                }
            }
            return response;
        }
        private ArticlePriceData GetArticlePriceData(int articleId, double price, int qty){
            const double iva = 0.16;
            decimal unitPrice = Convert.ToDecimal(price);
            decimal taxPerUnit = Convert.ToDecimal(price * iva);
            decimal unitPriceWTax = unitPrice + taxPerUnit;
            decimal totalPrice = unitPrice * qty;
            decimal totalPriceWTax = unitPriceWTax * qty;
            decimal totalTax = taxPerUnit * qty;
            return new ArticlePriceData(articleId, totalPrice, totalTax, qty, unitPrice, unitPriceWTax);

        }

        private ClientData GetClientData(int clientId, FbConnection conn, FbTransaction trans){
            ClientData clientData;
            string queryGen = $"SELECT FIRST 1 CLAVE_CLIENTE FROM CLAVES_CLIENTES WHERE CLAVE_CLIENTE_ID = @clientId";
            using(FbCommand cmd = new FbCommand(queryGen, conn, trans)){
                cmd.Parameters.AddWithValue("@clientId", clientId);
                long clientCode = Convert.ToInt64(cmd.ExecuteScalar());
                clientData = new ClientData(clientId, clientCode);
            };
            return clientData;
        }
        private string CalculateCompleteFolio(string pre){
            int number = 1 ;
            return pre + number.ToString().PadLeft(7, '0');
        }
        private long GetNextId(FbConnection conn, FbTransaction trans, string table){
            long nextId =0;
            string queryGen = $"SELECT NEXT VALUE FOR {table} FROM RDB$DATABASE;";
            using (FbCommand cmd = new FbCommand(queryGen, conn, trans))
            {
                nextId = Convert.ToInt64(cmd.ExecuteScalar());
            }
            return nextId;
        }

    }
}
public record MicroInventory(int productId, string productCode, string description, string category, int sucId, int qty, string salePrice, object image); 
public record ClientData(int id, long claveCliente);
public record ArticlePriceData(int articleId, decimal netPrice, decimal tax, int units, decimal unitPrice, decimal unitPriceWTax);
public record ResponseQuote(string folio, string docId, bool done);
