using System;
using System.Net;

namespace PasswordCrackerCentralized
{
    class Program
    {
        static void Main(string[] args)
        {
            string dict = "webster-dictionary.txt";
            int chunkSize = 5000;
            int port = 9000;

            var master = new CrackerMasterSimple(dict, chunkSize);
            Console.WriteLine("Starting master...");
            master.Start(IPAddress.Any, port);
        }
    }
}
