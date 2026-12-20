using System;
using System.IO;
using NUnit.Framework;

namespace Ombi.Tests
{
    [TestFixture]
    public class SpaBaseUrlTests
    {
        [TestCase("", "/")]
        [TestCase("/", "/")]
        [TestCase("/requests", "/requests/")]
        [TestCase("/requests/", "/requests/")]
        [TestCase("/nested/a&b", "/nested/a&amp;b/")]
        [TestCase("/cost/$&", "/cost/$&amp;/")]
        public void PreservesAdjacentMarkupAcrossRestarts(string path, string expected)
        {
            const string bundle = "<script src=\"main.js\" integrity=\"abc\"></script>";
            var html = Program.ApplySpaBaseUrl("<base href=\"/\" />" + bundle, path);
            Assert.That(html, Is.EqualTo($"<base href=\"{expected}\">" + bundle));
            Assert.That(Program.ApplySpaBaseUrl(html, path), Is.EqualTo(html));
            Assert.That(Program.ApplySpaBaseUrl(html, ""), Is.EqualTo("<base href=\"/\">" + bundle));
        }

        [TestCase("//example.invalid")]
        [TestCase("/\\example.invalid")]
        [TestCase("https://example.invalid")]
        public void RejectsExternalBases(string path)
        {
            Assert.Throws<ArgumentException>(() => Program.ApplySpaBaseUrl("<base href=\"/\">", path));
        }

        [TestCase("<head></head>")]
        [TestCase("<base href=\"/\"><base href=\"/other/\">")]
        public void RejectsUnexpectedTemplates(string html)
        {
            Assert.Throws<InvalidDataException>(() => Program.ApplySpaBaseUrl(html, "/requests"));
        }
    }
}
