using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Org.BouncyCastle.Pkix;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Utilities.Collections;
using Org.BouncyCastle.Utilities.Date;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.X509.Store;

namespace PartDbScanner
{
    /// <summary>Decides whether a server certificate can be trusted.</summary>
    public static class CertificateCheck
    {
        private const string ServerAuth = "1.3.6.1.5.5.7.3.1";

        public static IList Load(string pemFile)
        {
            ArrayList list = new ArrayList();
            using (FileStream f = new FileStream(pemFile, FileMode.Open, FileAccess.Read))
                list.AddRange(new X509CertificateParser().ReadCertificates(f));
            return list;
        }

        /// <param name="chain">X509Certificates as the server sent them, its own first</param>
        /// <param name="roots">X509Certificates that are trusted</param>
        /// <returns>null if all is well, otherwise the reason to show to the user</returns>
        public static string Problem(IList chain, string host, DateTime utcNow, IList roots)
        {
            if (chain.Count == 0) return "The server sent no certificate.";
            X509Certificate leaf = (X509Certificate)chain[0];

            string dates = DateProblem(leaf, utcNow);
            if (dates != null) return dates;
            if (!CoversHost(leaf, host)) return "The server's certificate is not for " + host + ".";
            IList usage = leaf.GetExtendedKeyUsage();
            if (usage != null && !usage.Contains(ServerAuth)) return "The server's certificate is not meant for servers.";

            try
            {
                HashSet anchors = new HashSet();
                foreach (X509Certificate root in roots) anchors.Add(new TrustAnchor(root, null));
                X509CertStoreSelector target = new X509CertStoreSelector();
                target.Certificate = leaf;
                PkixBuilderParameters p = new PkixBuilderParameters(anchors, target);
                p.AddStore(X509StoreFactory.Create("Certificate/Collection", new X509CollectionStoreParameters(chain)));
                p.IsRevocationEnabled = false;
                p.Date = new DateTimeObject(utcNow);
                new PkixCertPathBuilder().Build(p);
                return null;
            }
            catch (GeneralSecurityException)
            {
                return "The server's certificate is not trusted (no valid chain to roots.pem).";
            }
        }

        public static string DateProblem(X509Certificate leaf, DateTime utcNow)
        {
            if (utcNow >= leaf.NotBefore && utcNow <= leaf.NotAfter) return null;
            return "The server's certificate is valid " + Day(leaf.NotBefore) + " to " + Day(leaf.NotAfter)
                + ", but this device's date is " + Day(utcNow) + ". Check the device's clock.";
        }

        private static string Day(DateTime d)
        {
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        /// <summary>The DNS names in a certificate, for the log.</summary>
        public static string Names(X509Certificate leaf)
        {
            string all = "";
            ICollection names = leaf.GetSubjectAlternativeNames();
            if (names != null) foreach (IList entry in names) all += entry[1] + " ";
            return all.Length > 0 ? all : "no names";
        }

        private static bool CoversHost(X509Certificate leaf, string host)
        {
            ICollection names = leaf.GetSubjectAlternativeNames();
            if (names == null) return false;
            foreach (IList entry in names)
            {
                // Entry = type and value; type 2 is a DNS name
                if ((int)entry[0] == 2 && NameMatches((string)entry[1], host)) return true;
            }
            return false;
        }

        /// <summary>A wildcard stands for exactly one whole label: *.a.b covers x.a.b only.</summary>
        private static bool NameMatches(string pattern, string host)
        {
            pattern = pattern.ToLower(CultureInfo.InvariantCulture);
            host = host.ToLower(CultureInfo.InvariantCulture);
            if (!pattern.StartsWith("*.")) return pattern == host;
            int dot = host.IndexOf('.');
            return dot > 0 && pattern.IndexOf('.', 2) > 0 && host.Substring(dot) == pattern.Substring(1);
        }
    }
}
