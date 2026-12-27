using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using meteorIngestApp.Models;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.IO;
using PagedList;
using PagedList.Core;
using Microsoft.AspNetCore.Routing;

namespace meteorIngestApp.Controllers
{
    //




    public class PageModelList<T> : skyImageWS.SkyImage
    {
        public IEnumerable<T> Items { get; set; }
        public int Count
        {
            get
            {
                if (Items == null)
                {
                    return 0;
                }

                return Items.Count();
            }
        }

        public IPagedList<T> PList { get; set; }
    }
    //

    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        //private string webAPIurl = "https://imageingest.azurewebsites.net/api/";
        private string webAPIurl = "http://localhost:3333/api/";
        public HomeController(ILogger<HomeController> logger)
        {
            _logger = logger;
        }

        public async Task<IActionResult> images(string sortOrder, string currentFilter, string searchString, int? pageNumber)
        //    public IActionResult images(string sortOrder, string currentFilter, string searchString, int? page)
        {

            IEnumerable<skyImageWS.SkyImage> images = null;

            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentPage"] = pageNumber;
            if (searchString != null)
            {
                pageNumber = 1;
            }
            else
            {
                searchString = currentFilter;
            }

            ViewData["CurrentFilter"] = searchString;

            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                //HTTP GET
                var responseTask = client.GetAsync("skyImages");
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {
                    var readTask = result.Content.ReadAsAsync<IList<skyImageWS.SkyImage>>();
                    readTask.Wait();
                    //
                    images = readTask.Result;

                    ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
                    ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
                    var anImage = from a in images select a;
                    switch (sortOrder)
                    {
                        case "name_desc":
                            images = images.OrderByDescending(s => s.Filename);
                            break;
                        case "Date":
                            images = images.OrderBy(s => s.Date);
                            break;
                        case "date_desc":
                            images = images.OrderByDescending(s => s.Date);
                            break;
                        default:

                            break;
                    }
                    //return View(await images.ToList());
                    ViewBag.NameSortParm = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
                    ViewBag.DateSortParm = sortOrder == "Date" ? "date_desc" : "Date";

                    if (!String.IsNullOrEmpty(searchString))
                    {
                        images = images.Where(s => s.Filename.Contains(searchString)
                                               || s.Camera.Contains(searchString));
                    }
                    switch (sortOrder)
                    {
                        case "name_desc":
                            images = images.OrderByDescending(s => s.Filename);
                            break;
                        case "Date":
                            images = images.OrderBy(s => s.Date);
                            break;
                        case "date_desc":
                            images = images.OrderByDescending(s => s.Date);
                            break;
                        default:

                            break;
                    }



                    ////


                }
                else //web api sent error response 
                {
                    //log response status here..

                    images = Enumerable.Empty<skyImageWS.SkyImage>();

                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            int pageSize = 25;

            ////return View(images.(pageNumber, pageSize));
            //return View( PaginatedList<skyImageWS.SkyImage>.CreateAsync(images, pageNumber ?? 1, pageSize));


            return View(await PaginatedList<skyImageWS.SkyImage>.CreateAsync(images, pageNumber ?? 1, pageSize));


        }



        public IActionResult edit(int id, string sortOrder, string currentFilter, string searchString, int? pageNumber)
        {

            skyImageWS.SkyImage image = null;
            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentPage"] = pageNumber;
            ViewData["CurrentSearchString"] = searchString;
            TempData["CurrentPage"] = pageNumber;
            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                //HTTP GET
                var responseTask = client.GetAsync(String.Format("skyImages/full/{0}", id));
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {
                    var readTask = result.Content.ReadAsAsync<skyImageWS.SkyImage>();
                    readTask.Wait();

                    image = readTask.Result;
                }
                else //web api sent error response 
                {
                    //log response status here..

                    image = new skyImageWS.SkyImage();//should be empty

                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            return View(image);
        }
        public IActionResult next(int rank, string sortOrder, string currentFilter, string searchString, bool allImages, int? pageNumber)
        {

            skyImageWS.SkyImage image = null;
            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentPage"] = pageNumber;
            ViewData["CurrentSearchString"] = searchString;
            TempData["CurrentPage"] = pageNumber;
            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                //HTTP GET
                var responseTask = client.GetAsync(String.Format("skyImages/fullnext/{0}", rank));
                try
                {
                    responseTask.Wait();
                }
                catch (AggregateException ex) when (ex.InnerException is HttpRequestException || ex.InnerException is TaskCanceledException)
                {
                    _logger.LogError(ex.InnerException, "Could not reach the image service");
                    return ReturnToImages("The image service could not be reached. Returning to the image list.", sortOrder, currentFilter, searchString, pageNumber);
                }

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {
                    var readTask = result.Content.ReadAsAsync<skyImageWS.SkyImage>();
                    readTask.Wait();

                    image = readTask.Result;
                }
                else //web api sent error response 
                {
                    return ReturnToImages(DescribeNavigationFailure(result, "There are no more images."), sortOrder, currentFilter, searchString, pageNumber);
                }
            }
            return RedirectToAction("Edit", new { id = image.SkyImageId, pageNumber = pageNumber });
        }

        private IActionResult ReturnToImages(string message, string sortOrder, string currentFilter, string searchString, int? pageNumber)
        {
            TempData["Message"] = message;
            return RedirectToAction("Images", new { sortOrder = sortOrder, currentFilter = currentFilter ?? searchString, pageNumber = pageNumber });
        }

        // 404 from fullnext/fullprev means there is no further image; its body is only filled in when an image row exists but its file is missing
        private string DescribeNavigationFailure(HttpResponseMessage result, string noMoreMessage)
        {
            if (result.StatusCode != System.Net.HttpStatusCode.NotFound)
            {
                _logger.LogError("Image service returned {StatusCode} while navigating", (int)result.StatusCode);
                return "The image service returned an error. Returning to the image list.";
            }

            var detail = result.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!String.IsNullOrWhiteSpace(detail) && detail.Contains("was not found"))
            {
                _logger.LogWarning("Navigation stopped: {Detail}", detail);
                return "The next image's file is missing from storage. Returning to the image list.";
            }

            return noMoreMessage + " Returning to the image list.";
        }
        public IActionResult prev(int rank, string sortOrder, string currentFilter, string searchString, bool allImages, int? pageNumber)
        {

            skyImageWS.SkyImage image = null;
            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentPage"] = pageNumber;
            ViewData["CurrentSearchString"] = searchString;
            TempData["CurrentPage"] = pageNumber;
            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                //HTTP GET
                var responseTask = client.GetAsync(String.Format("skyImages/fullprev/{0}", rank));
                try
                {
                    responseTask.Wait();
                }
                catch (AggregateException ex) when (ex.InnerException is HttpRequestException || ex.InnerException is TaskCanceledException)
                {
                    _logger.LogError(ex.InnerException, "Could not reach the image service");
                    return ReturnToImages("The image service could not be reached. Returning to the image list.", sortOrder, currentFilter, searchString, pageNumber);
                }

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {
                    var readTask = result.Content.ReadAsAsync<skyImageWS.SkyImage>();
                    readTask.Wait();

                    image = readTask.Result;
                }
                else //web api sent error response 
                {
                    return ReturnToImages(DescribeNavigationFailure(result, "There are no earlier images."), sortOrder, currentFilter, searchString, pageNumber);
                }
            }
            return RedirectToAction("Edit", new { id = image.SkyImageId, pageNumber = pageNumber });
        }
        public IActionResult delete(int id, int rank, string sortOrder, string currentFilter, string searchString, int? pageNumber)
        {

            skyImageWS.SkyImage image = null;
            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentPage"] = pageNumber;
            ViewData["CurrentSearchString"] = searchString;
            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                // client.BaseAddress = new Uri("https://localhost:44322/api/");
                //HTTP GET
                var responseTask = client.DeleteAsync(String.Format("skyImages/{0}", id));
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {
                    var readTask = result.Content.ReadAsAsync<skyImageWS.SkyImage>();
                    readTask.Wait();

                    image = readTask.Result;
                }
                else //web api sent error response 
                {
                    //log response status here..

                    image = new skyImageWS.SkyImage();//should be empty

                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            return RedirectToAction("Next", new RouteValueDictionary(
    new { controller = "Home", action = "Next", rank = rank, sortOrder = ViewData["CurrentSort"], currentFilter = ViewData["CurrentFilter"], searchString = ViewData["CurrentSearchString"], pageNumber = ViewData["CurrentPage"] }));
        }

        public IActionResult reorder()
        {

           
            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                // client.BaseAddress = new Uri("https://localhost:44322/api/");
                //HTTP GET
                var responseTask = client.GetAsync("skyImages/reorder");
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {
                   
                }
                else //web api sent error response 
                {
                    //log response status here..

                  

                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            return RedirectToAction("Images");
                        
        }

        public IActionResult deleteUnselected()
        {


            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                // client.BaseAddress = new Uri("https://localhost:44322/api/");
                //HTTP GET
                var responseTask = client.DeleteAsync("skyImages/deleteUnselected");
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {

                }
                else //web api sent error response 
                {
                    //log response status here..



                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            return RedirectToAction("Images");

        }

        public IActionResult deleteImageSet(int id, int rank, string sortOrder, string currentFilter, string searchString, int? pageNumber)
        {

            skyImageWS.SkyImage image = null;
            ViewData["CurrentSort"] = sortOrder;
            ViewData["NameSortParm"] = String.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["DateSortParm"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentPage"] = pageNumber;
            ViewData["CurrentSearchString"] = searchString;

            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                // client.BaseAddress = new Uri("https://localhost:44322/api/");
                //HTTP GET
                var responseTask = client.DeleteAsync(string.Format("skyImages/deleteImageSet/{0}",id));
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {

                }
                else //web api sent error response 
                {
                    //log response status here..



                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            return RedirectToAction("Next", new RouteValueDictionary(
new { controller = "Home", action = "Next", rank = rank, sortOrder = ViewData["CurrentSort"], currentFilter = ViewData["CurrentFilter"], searchString = ViewData["CurrentSearchString"], pageNumber = ViewData["CurrentPage"] }));

        }
        public IActionResult generateXML()
        {


            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                // client.BaseAddress = new Uri("https://localhost:44322/api/");
                //HTTP GET
                var responseTask = client.GetAsync("skyImages/generateXML");
                responseTask.Wait();

                var result = responseTask.Result;
                if (result.IsSuccessStatusCode)
                {

                }
                else //web api sent error response 
                {
                    //log response status here..



                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                }
            }
            return RedirectToAction("Images");

        }
        public IActionResult Save(skyImageWS.SkyImage si)
        {

            skyImageWS.SkyImage image = null;

            using (var client = new HttpClient())
            {
                client.BaseAddress = new Uri(webAPIurl);
                //
                // var streamWriter = new StreamWriter(client..GetRequestStream());
                var putTask = client.PutAsJsonAsync<skyImageWS.SkyImage>(String.Format("skyImages/{0}", si.SkyImageId), si);
                putTask.Wait();

                var result = putTask.Result;
                if (result.IsSuccessStatusCode)
                {
                    return RedirectToAction("Edit", new RouteValueDictionary(
                        new { controller = "Home", action = "Edit", id = si.SkyImageId, sortOrder = ViewData["CurrentSort"], currentFilter = ViewData["CurrentFilter"], searchString = ViewData["CurrentSearchString"], pageNumber = TempData["CurrentPage"] }));
                }


                //int id, string sortOrder, string currentFilter, string searchString, int? pageNumber


                else //web api sent error response 
                {
                    //log response status here..

                    image = new skyImageWS.SkyImage();//should be empty

                    ModelState.AddModelError(string.Empty, "Server error. Please contact administrator.");
                    return RedirectToAction("Edit", new RouteValueDictionary(
    new { controller = "Home", action = "Edit", id = si.SkyImageId, sortOrder = ViewData["CurrentSort"], currentFilter = ViewData["CurrentFilter"], searchString = ViewData["CurrentSearchString"], pageNumber = ViewData["CurrentPage"] }));
                }
            }

        }

        public IActionResult Index()
        {
            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
