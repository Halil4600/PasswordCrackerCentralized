using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;

namespace PasswordCrackerCentralized
{
    public class CrackerMasterSimple
    {
        private readonly BlockingCollection<List<string>> _chunks = new BlockingCollection<List<string>>();
        private readonly object _resultsLock = new object();

        // Brug Tuple for at undgå nyere tuple-syntax
        private readonly List<Tuple<string, string>> _pwEntries = new List<Tuple<string, string>>();
        private readonly string _dictPath;
        private readonly int _chunkSize;

        public CrackerMasterSimple(string dictPath = "webster-dictionary.txt", int chunkSize = 5000)
        {
            _dictPath = dictPath;
            _chunkSize = chunkSize;
            LoadPasswords("passwords.txt");
            Task.Run(new Action(CreateChunks));
        }

        public void Start(IPAddress listenOn, int port)
        {
            var listener = new TcpListener(listenOn, port);
            listener.Start();
            Console.WriteLine("Master listening on {0}:{1}", listenOn, port);

            while (true)
            {
                var client = listener.AcceptTcpClient();
                Task.Run(() => HandleConnection(client));
            }
        }

        private void HandleConnection(TcpClient client)
        {
            try
            {
                using (NetworkStream ns = client.GetStream())
                using (StreamReader sr = new StreamReader(ns))
                using (StreamWriter sw = new StreamWriter(ns) { AutoFlush = true })
                {
                    int requestCount = 0;
                    string request;
                    while ((request = sr.ReadLine()) != null)
                    {
                        requestCount++;

                        // Log ALT der ikke er chunk (fx "passwords")
                        if (!request.Equals("chunk", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine("Request '{0}' from {1}", request, client.Client.RemoteEndPoint);
                        }
                        else if (requestCount % 5 == 0) // log kun hver 5. chunk
                        {
                            Console.WriteLine("Chunk request #{0} from {1}", requestCount, client.Client.RemoteEndPoint);
                        }

                        if (request.Equals("passwords", StringComparison.OrdinalIgnoreCase))
                        {
                            // send password list as JSON array of { Username, Hash }
                            var dto = new List<object>(_pwEntries.Count);
                            foreach (var e in _pwEntries)
                            {
                                dto.Add(new { Username = e.Item1, Hash = e.Item2 });
                            }
                            string json = JsonSerializer.Serialize(dto);
                            sw.WriteLine(json);
                            continue;
                        }

                        if (request.Equals("chunk", StringComparison.OrdinalIgnoreCase))
                        {
                            var chunk = GetChunkOrEmpty();
                            sw.WriteLine(JsonSerializer.Serialize(chunk));

                            // read matches until <ENDRESULTS>
                            var matches = new List<string>();
                            string line;
                            while ((line = sr.ReadLine()) != null)
                            {
                                if (line == "<ENDRESULTS>") break;
                                if (!string.IsNullOrWhiteSpace(line)) matches.Add(line);
                            }

                            if (matches.Count > 0)
                            {
                                SaveMatches(matches);
                                // altid vis matches når gemt
                                Console.WriteLine("✔ Saved {0} matches from {1}", matches.Count, client.Client.RemoteEndPoint);
                            }

                            if (chunk == null || chunk.Count == 0)
                            {
                                Console.WriteLine("No more chunks -> closing connection for {0}.", client.Client.RemoteEndPoint);
                                break;
                            }
                            continue;
                        }

                        sw.WriteLine("UNKNOWN");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("HandleConnection error: " + ex.Message);
            }
            finally
            {
                try { client.Close(); } catch { }
            }
        }

        private void LoadPasswords(string path)
        {
            _pwEntries.Clear();

            if (!File.Exists(path))
            {
                Console.WriteLine("passwords.txt not found.");
                return;
            }

            string[] lines = null;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Could not read passwords.txt: " + ex.Message);
                return;
            }

            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] p = line.Split(new char[] { ':' }, 2);
                if (p.Length != 2) continue;
                string username = p[0];
                string hash = p[1];
                try
                {
                    Convert.FromBase64String(hash);
                    _pwEntries.Add(Tuple.Create(username, hash));
                }
                catch
                {
                    // ignorer ugyldig linje
                }
            }

            Console.WriteLine("Loaded {0} password entries.", _pwEntries.Count);
        }

        private List<string> GetChunkOrEmpty()
        {
            try
            {
                List<string> chunk;
                if (_chunks.TryTake(out chunk, 2000))
                    return chunk;
                if (_chunks.IsCompleted)
                    return new List<string>();
                return new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        private void SaveMatches(List<string> matches)
        {
            lock (_resultsLock)
            {
                try
                {
                    File.AppendAllLines("results_matches.txt", matches);
                    Console.WriteLine("Saved {0} matches.", matches.Count);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("SaveMatches error: " + ex.Message);
                }
            }
        }

        private void CreateChunks()
        {
            try
            {
                if (!File.Exists(_dictPath))
                {
                    Console.WriteLine("Dictionary not found: " + _dictPath);
                    _chunks.CompleteAdding();
                    return;
                }

                FileStream fs = null;
                StreamReader sr = null;
                try
                {
                    fs = new FileStream(_dictPath, FileMode.Open, FileAccess.Read);
                    sr = new StreamReader(fs);
                    var buffer = new List<string>(_chunkSize);
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        buffer.Add(line.Trim());
                        if (buffer.Count >= _chunkSize)
                        {
                            _chunks.Add(new List<string>(buffer));
                            buffer.Clear();
                        }
                    }
                    if (buffer.Count > 0) _chunks.Add(new List<string>(buffer));
                }
                finally
                {
                    if (sr != null) sr.Dispose();
                    if (fs != null) fs.Dispose();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("CreateChunks error: " + ex.Message);
            }
            finally
            {
                _chunks.CompleteAdding();
                Console.WriteLine("Chunks produced (CompleteAdding).");
            }
        }
    }
}
