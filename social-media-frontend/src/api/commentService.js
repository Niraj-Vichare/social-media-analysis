import axios from "axios";


class CommentService
{
    
    async fetchComments(page,size,filter)
    {
        try{
            var response = await axios.get("/api/comments",{
                params:{
                    page:page,
                    size:size,
                    filter:filter
                }
            });
            console.log("Fetched comments:", response.data);
            return response.data;
        }catch(error)
        {
            console.error("Error fetching comments:", error);
            throw error;
        }

    }

    async exportComments()
    {
        

    }

}



const commentService = new CommentService();
export default commentService;